using SchoolLibrary.Api.ExceptionHandling;
using SchoolLibrary.Api.HealthChecks;
using SchoolLibrary.Infrastructure.Data;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using System.Net;
using SchoolLibrary.Api.Configuration;
using Microsoft.Extensions.Options;
using SchoolLibrary.Infrastructure;
using SchoolLibrary.Infrastructure.Identity;
using System.Threading.RateLimiting;

namespace SchoolLibrary.Api
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var migrateOnly = args.Contains("--migrate", StringComparer.Ordinal);
            var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--migrate").ToArray());
            if (builder.Configuration["PORT"] is { Length: > 0 } portValue)
            {
                if (!int.TryParse(portValue, out var port) || port is < 1 or > 65535)
                    throw new InvalidOperationException("PORT must be a valid TCP port.");
                builder.WebHost.UseUrls($"http://*:{port}");
            }

            // Add services to the container.

            builder.Services.AddControllers();
            builder.Services.AddOpenApi();
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy("password-recovery", context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 5,
                            Window = TimeSpan.FromMinutes(15),
                            QueueLimit = 0
                        }));
            });

            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

            builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

            builder.Services.AddSingleton<IValidateOptions<CorsSettings>, CorsSettingsValidator>();
            builder.Services.AddOptions<CorsSettings>()
                .Bind(builder.Configuration.GetSection(CorsSettings.SectionName))
                .ValidateOnStart();
            builder.Services.AddCors();
            builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
                .Configure<IOptions<CorsSettings>>((options, settings) =>
                    options.AddPolicy("AngularClient", policy => policy
                        .WithOrigins(settings.Value.AllowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials()));

            builder.Services.AddSingleton<IValidateOptions<ReverseProxySettings>, ReverseProxySettingsValidator>();
            builder.Services.AddOptions<ReverseProxySettings>()
                .Bind(builder.Configuration.GetSection(ReverseProxySettings.SectionName))
                .ValidateOnStart();
            builder.Services.AddOptions<ForwardedHeadersOptions>()
                .Configure<IOptions<ReverseProxySettings>>((options, settings) =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.None;
                    if (!settings.Value.Enabled) return;
                    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                    // Railway sets X-Real-IP, not an arbitrary client-provided X-Forwarded-For chain.
                    options.ForwardedForHeaderName = "X-Real-IP";
                    options.ForwardLimit = 1;
                    options.KnownIPNetworks.Clear();
                    options.KnownProxies.Clear();
                    if (!settings.Value.TrustAllProxies)
                        foreach (var proxy in settings.Value.KnownProxies)
                            options.KnownProxies.Add(IPAddress.Parse(proxy));
                });
            builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessHealthCheck>("postgres");

            await using var app = builder.Build();
            if (migrateOnly)
            {
                // An explicit release command; never migrate during ordinary HTTP startup.
                await using var scope = app.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
                return;
            }

            app.UseForwardedHeaders();

            app.UseExceptionHandler();
            // Complete empty 401/403/404/429 responses without replacing existing payloads.
            app.UseStatusCodePages();

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
            }

            // Railway probes health over HTTP; health endpoints contain no application data.
            app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"),
                branch => branch.UseHttpsRedirection());

            app.UseRateLimiter();

            app.UseCors("AngularClient");

            app.UseAuthentication();
            app.UseAuthorization();


            app.MapControllers();
            app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
            app.MapHealthChecks("/health/ready").AllowAnonymous();

            // Validate external-service settings before startup touches the database.
            app.Services.GetRequiredService<IStartupValidator>().Validate();
            await IdentitySeeder.SeedRolesAsync(app.Services);

            await app.RunAsync();
        }
    }
}

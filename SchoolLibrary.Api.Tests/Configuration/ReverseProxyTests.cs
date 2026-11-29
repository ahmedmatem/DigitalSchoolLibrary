using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.DependencyInjection;
using SchoolLibrary.Api.Configuration;
using SchoolLibrary.Api.Tests.Infrastructure;
using Xunit;

namespace SchoolLibrary.Api.Tests.Configuration;

public class ReverseProxyTests
{
    [Theory]
    [InlineData(false, false, "192.0.2.10", 307)]
    [InlineData(true, false, "192.0.2.10", 401)]
    [InlineData(true, false, "192.0.2.11", 307)]
    [InlineData(true, true, "192.0.2.11", 401)]
    public async Task ForwardedHttps_IsAcceptedOnlyUnderConfiguredTrust(bool enabled, bool trustAll, string peer, int expected)
    {
        using var factory = new LibraryApiFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<ReverseProxySettings>(options =>
            {
                options.Enabled = enabled;
                options.TrustAllProxies = trustAll;
                options.KnownProxies = ["192.0.2.10"];
            });
            services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = 443);
        }));
        var response = await host.Server.SendAsync(context => SetRequest(context, "/api/auth/me", peer));
        Assert.Equal(expected, response.Response.StatusCode);
    }

    [Fact]
    public async Task PasswordRecoveryRateLimit_UsesTrustedRealIp_AndIgnoresForwardedForSpoofing()
    {
        using var factory = new LibraryApiFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<ReverseProxySettings>(options =>
            {
                options.Enabled = true;
                options.KnownProxies = ["192.0.2.10"];
            })));
        async Task<int> Send(string realIp, string spoofedIp)
        {
            var response = await host.Server.SendAsync(context =>
            {
                SetRequest(context, "/api/auth/forgot-password", "192.0.2.10");
                context.Request.Headers["X-Real-IP"] = realIp;
                context.Request.Headers["X-Forwarded-For"] = spoofedIp;
                context.Request.Method = "POST";
                var bytes = Encoding.UTF8.GetBytes("{\"email\":\"unknown@example.com\"}");
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = bytes.Length;
                context.Request.Body = new MemoryStream(bytes);
            });
            return response.Response.StatusCode;
        }
        for (var i = 0; i < 5; i++) Assert.Equal(200, await Send("203.0.113.1", $"198.51.100.{i + 1}"));
        Assert.Equal(429, await Send("203.0.113.1", "198.51.100.99"));
        Assert.Equal(200, await Send("203.0.113.2", "198.51.100.99"));
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoints_AreAnonymousAndDoNotRedirectHttp(string path)
    {
        using var factory = new LibraryApiFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = 443)));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "not-an-ip")]
    public void InvalidProxyTrust_PreventsStartup(bool trustAll, string proxy)
    {
        using var factory = new LibraryApiFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<ReverseProxySettings>(options =>
            {
                options.Enabled = true;
                options.TrustAllProxies = trustAll;
                options.KnownProxies = proxy.Length == 0 ? [] : [proxy];
            })));
        var exception = Assert.ThrowsAny<Exception>(() => host.CreateClient());
        Assert.Contains("ReverseProxy", exception.ToString());
    }

    private static void SetRequest(HttpContext context, string path, string peer)
    {
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = path;
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Real-IP"] = "203.0.113.1";
    }
}

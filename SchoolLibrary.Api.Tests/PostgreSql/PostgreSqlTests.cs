using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SchoolLibrary.Api.Tests.Infrastructure;
using SchoolLibrary.Application.Common.Interfaces;
using SchoolLibrary.Application.Common.Models;
using SchoolLibrary.Application.DTOs.AuthDtos;
using SchoolLibrary.Application.DTOs.ResourceDTOs;
using SchoolLibrary.Domain.Entities;
using SchoolLibrary.Domain.Enums;
using SchoolLibrary.Infrastructure.Data;
using SchoolLibrary.Infrastructure.Identity;
using Xunit;

namespace SchoolLibrary.Api.Tests.PostgreSql;

[Trait("Category", "PostgreSql")]
public class PostgreSqlTests : IAsyncLifetime
{
    private readonly string databaseName = "schoollibrary_test_" + Guid.NewGuid().ToString("N");
    private string adminConnection = null!;
    private string connectionString = null!;
    private LibraryApiFactory factory = null!;

    public async Task InitializeAsync()
    {
        adminConnection = Environment.GetEnvironmentVariable("SCHOOLLIBRARY_TEST_POSTGRES")!;
        var settings = new NpgsqlConnectionStringBuilder(adminConnection) { Database = databaseName, Pooling = false };
        connectionString = settings.ConnectionString;
        await using var server = new NpgsqlConnection(adminConnection);
        await server.OpenAsync();
        await using var command = server.CreateCommand();
        // This identifier is generated here, never supplied by a user/connection string.
        command.CommandText = $"CREATE DATABASE \"{databaseName}\"";
        await command.ExecuteNonQueryAsync();
        try
        {
            await using var db = Context();
            await db.Database.MigrateAsync();
            factory = new LibraryApiFactory(connectionString);
        }
        catch
        {
            await DropDatabaseAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (factory is not null) await factory.DisposeAsync();
        await DropDatabaseAsync();
    }

    private async Task DropDatabaseAsync()
    {
        await using var server = new NpgsqlConnection(adminConnection);
        await server.OpenAsync();
        await using var command = server.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }

    private ApplicationDbContext Context() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseNpgsql(connectionString)
        .ConfigureWarnings(w => w.Throw(RelationalEventId.BoolWithDefaultWarning)).Options);

    [PostgreSqlFact]
    public async Task Migrations_SeedFreshDatabase_AreIdempotent_AndMatchModel()
    {
        await using var db = Context();
        Assert.Equal(2, (await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(8, await db.GradeLevels.CountAsync());
        Assert.NotEmpty(await db.SchoolClasses.ToListAsync());
        Assert.NotEmpty(await db.Subjects.ToListAsync());
        Assert.NotEmpty(await db.Categories.ToListAsync());
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        using var client = factory.CreateHttpsClient(); // Starts the actual API/IdentitySeeder.
        Assert.Equal(3, await db.Roles.CountAsync());
    }

    [PostgreSqlTheory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public async Task CollectionType_DefaultAndExplicitValues_RoundTrip(int input, int expected)
    {
        await using var db = Context();
        var category = new Category { Name = "Collection probe", CollectionType = (ResourceCollectionType)input };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var resource = NewResource(category.Id);
        resource.CollectionType = (ResourceCollectionType)input;
        resource.SubjectId = expected == 1 ? await db.Subjects.Select(s => s.Id).FirstAsync() : null;
        db.Resources.Add(resource);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal((ResourceCollectionType)expected, (await db.Categories.SingleAsync(c => c.Id == category.Id)).CollectionType);
        Assert.Equal((ResourceCollectionType)expected, (await db.Resources.SingleAsync(r => r.Id == resource.Id)).CollectionType);
    }

    [PostgreSqlTheory]
    [InlineData(true, "CK_Resources_CollectionSubject")]
    [InlineData(false, "CK_Resources_ELibraryVisibility")]
    public async Task Constraints_RejectInvalidELibraryRows(bool invalidSubject, string constraint)
    {
        await using var db = Context();
        var category = await AddCategoryAsync(db);
        var resource = NewResource(category.Id);
        if (invalidSubject) resource.SubjectId = await db.Subjects.Select(s => s.Id).FirstAsync();
        else resource.IsPubliclyVisible = false;
        db.Resources.Add(resource);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }

    [PostgreSqlFact]
    public async Task GradeLevel_OutsideSupportedRange_IsRejectedByDatabase()
    {
        await using var db = Context();
        db.GradeLevels.Add(new GradeLevel { Id = 99, Number = 13 });
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal("CK_GradeLevels_Number", postgres.ConstraintName);
    }

    [PostgreSqlFact]
    public async Task CatalogSearch_IsCaseInsensitive_ForCyrillicAndLiteralWildcards_AndPreservesUtc()
    {
        await using var db = Context();
        var category = await AddCategoryAsync(db);
        var resource = NewResource(category.Id);
        resource.Title = "АЛГЕБРА MixedCase 100%_точно";
        resource.CreatedAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        db.Resources.Add(resource);
        var other = NewResource(category.Id);
        other.Title = "АЛГЕБРА MixedCase 100abточно";
        db.Resources.Add(other);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var stored = await db.Resources.SingleAsync(r => r.Id == resource.Id);
        Assert.Equal(resource.CreatedAtUtc, stored.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, stored.CreatedAtUtc.Kind);
        using var client = factory.CreateHttpsClient();
        foreach (var term in new[] { "алгебра", "mixedcase", "100%_точно" })
        {
            var result = await client.GetFromJsonAsync<PagedResult<PublicResourceListDto>>(
                "/api/resources?search=" + Uri.EscapeDataString(term));
            Assert.Contains(result!.Items, item => item.Id == resource.Id);
            if (term == "100%_точно") Assert.DoesNotContain(result.Items, item => item.Id == other.Id);
        }
    }

    [PostgreSqlFact]
    public async Task Update_AfterConcurrentDelete_ThrowsConcurrencyException()
    {
        await using var stale = Context();
        var category = await AddCategoryAsync(stale);
        await using (var other = Context())
            await other.Categories.Where(c => c.Id == category.Id).ExecuteDeleteAsync();
        category.Name = "Stale update";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
    }

    [PostgreSqlFact]
    public async Task Authentication_PasswordLifecycle_PersistsFlagsAndInvalidatesCookies()
    {
        var email = new RecordingEmailSender();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(email);
        }));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var registered = await client.PostAsJsonAsync("/api/auth/register", new RegisterDto
        {
            FirstName = "Test", FatherName = "Test", LastName = "Student", Email = "student@example.com",
            Password = "current123", ConfirmPassword = "current123"
        });
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var me = (await client.GetFromJsonAsync<MeDto>("/api/auth/me"))!;
        Assert.Contains("Student", me.Roles);
        Assert.False(me.MustChangePassword);
        using (var logout = await client.PostAsync("/api/auth/logout", null))
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        await LoginAsync(client, "student@example.com", "current123");

        Guid adminId;
        using (var scope = host.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var admin = NewUser("admin@example.com");
            Assert.True((await users.CreateAsync(admin, "admin123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
            adminId = admin.Id;
        }
        using var adminClient = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await LoginAsync(adminClient, "admin@example.com", "admin123");
        using var reset = await adminClient.PostAsJsonAsync($"/api/admin/users/{me.Id}/reset-password", new { temporaryPassword = "temporary123" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        await LoginAsync(client, "student@example.com", "temporary123");
        Assert.True((await client.GetFromJsonAsync<MeDto>("/api/auth/me"))!.MustChangePassword);
        using var wrong = await client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordDto
        { CurrentPassword = "wrong123", NewPassword = "changed123", ConfirmNewPassword = "changed123" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.True((await client.GetFromJsonAsync<MeDto>("/api/auth/me"))!.MustChangePassword);
        using var changed = await client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordDto
        { CurrentPassword = "temporary123", NewPassword = "changed123", ConfirmNewPassword = "changed123" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.False((await client.GetFromJsonAsync<MeDto>("/api/auth/me"))!.MustChangePassword);
        using (var fresh = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        {
            await LoginAsync(fresh, "student@example.com", "temporary123", HttpStatusCode.Unauthorized);
            await LoginAsync(fresh, "student@example.com", "changed123");
        }
        using var forgot = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordDto { Email = "student@example.com" });
        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        Assert.NotNull(email.ResetUrl);
        var query = QueryHelpers.ParseQuery(new Uri(email.ResetUrl).Query);
        var request = new ResetPasswordDto { Email = "student@example.com", Token = query["token"].ToString(), NewPassword = "recovered123", ConfirmNewPassword = "recovered123" };
        using var invalid = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordDto
        { Email = request.Email, Token = "invalid-token", NewPassword = request.NewPassword, ConfirmNewPassword = request.NewPassword });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var recovered = await client.PostAsJsonAsync("/api/auth/reset-password", request);
        Assert.Equal(HttpStatusCode.NoContent, recovered.StatusCode);
        using var replay = await client.PostAsJsonAsync("/api/auth/reset-password", request);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        await LoginAsync(client, "student@example.com", "changed123", HttpStatusCode.Unauthorized);
        await LoginAsync(client, "student@example.com", "recovered123");
        Assert.False((await client.GetFromJsonAsync<MeDto>("/api/auth/me"))!.MustChangePassword);
        await using var db = Context();
        Assert.False((await db.Users.SingleAsync(u => u.Id == me.Id)).MustChangePassword);
        Assert.True(await db.AdminAuditLogs.AnyAsync(a => a.AdminUserId == adminId));
    }

    [PostgreSqlFact]
    public async Task Resources_CreateUpdateSaveSearchAndArchive_PersistThroughApi()
    {
        using var client = factory.CreateHttpsClient();
        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var admin = NewUser("catalog-admin@example.com");
            admin.FirstName = "Администратор";
            Assert.True((await users.CreateAsync(admin, "admin123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
            userId = admin.Id;
        }
        await LoginAsync(client, "catalog-admin@example.com", "admin123");
        await using var db = Context();
        var category = await AddCategoryAsync(db);
        var model = new CreateResourceDto
        {
            Title = "Каталог PostgreSQL", Description = "Ресурс за проверка на PostgreSQL през реалния API.",
            CategoryId = category.Id, CollectionType = ResourceCollectionType.ELibrary,
            Type = ResourceType.ExternalLink, ExternalUrl = "https://example.com",
            AudienceType = ResourceAudienceType.AllStudents, IsPubliclyVisible = true
        };
        using var created = await client.PostAsJsonAsync("/api/resources", model);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var resourceId = body.GetProperty("id").GetGuid();
        var row = await db.Resources.AsNoTracking().SingleAsync(r => r.Id == resourceId);
        Assert.Equal(userId, row.SubmittedByUserId);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAtUtc.Kind);
        Assert.Equal(ResourceModerationStatus.Approved, row.ModerationStatus);
        using var updated = await client.PutAsJsonAsync($"/api/resources/{resourceId}", new UpdateResourceDto
        {
            Title = "Обновен PostgreSQL ресурс", Description = model.Description,
            CategoryId = category.Id, CollectionType = model.CollectionType,
            Type = model.Type, ExternalUrl = model.ExternalUrl,
            AudienceType = model.AudienceType, IsPubliclyVisible = true
        });
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        row = await db.Resources.AsNoTracking().SingleAsync(r => r.Id == resourceId);
        Assert.Equal("Обновен PostgreSQL ресурс", row.Title);
        Assert.NotNull(row.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, row.UpdatedAtUtc.Value.Kind);
        using var saved = await client.PostAsync($"/api/saved-resources/{resourceId}", null);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var results = await client.GetFromJsonAsync<PagedResult<SavedResourceDto>>(
            "/api/saved-resources?search=" + Uri.EscapeDataString("обновен"));
        var savedItem = Assert.Single(results!.Items);
        Assert.Equal(resourceId, savedItem.Id);
        Assert.Equal(DateTimeKind.Utc, savedItem.SavedAtUtc.Kind);
        var accounts = await client.GetFromJsonAsync<PagedResult<SchoolLibrary.Application.DTOs.AdminUserDtos.AdminUserListItemDto>>(
            "/api/admin/users?search=" + Uri.EscapeDataString("администратор"));
        Assert.Contains(accounts!.Items, u => u.Id == userId);
        using var archived = await client.PatchAsync($"/api/resources/{resourceId}/archive", null);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        row = await db.Resources.AsNoTracking().SingleAsync(r => r.Id == resourceId);
        Assert.True(row.IsArchived);
        Assert.Equal(DateTimeKind.Utc, row.ArchivedAtUtc!.Value.Kind);
        var catalog = await client.GetFromJsonAsync<PagedResult<PublicResourceListDto>>("/api/resources");
        Assert.DoesNotContain(catalog!.Items, r => r.Id == resourceId);
    }

    [PostgreSqlFact]
    public async Task DataProtectionMigration_UpgradesInitialDatabase_WithoutLosingExistingData()
    {
        await using var db = Context();
        var initial = db.Database.GetMigrations().First();
        await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(initial);
        var retained = await AddCategoryAsync(db);
        await db.Database.MigrateAsync();
        Assert.True(await db.Categories.AnyAsync(c => c.Id == retained.Id));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.DataProtectionKeys.ToListAsync());
    }

    [PostgreSqlFact]
    public async Task PersistedKeys_KeepCookieAndPasswordResetTokenValid_AcrossHostRestart()
    {
        var email = new RecordingEmailSender();
        string cookie;
        using (var first = new LibraryApiFactory(connectionString, usePersistentKeys: true))
        using (var firstHost = first.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(email);
        })))
        using (var client = firstHost.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        {
            using var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterDto
            {
                FirstName = "Test", FatherName = "Test", LastName = "Student", Email = "restart@example.com",
                Password = "current123", ConfirmPassword = "current123"
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
                .Where(value => value.StartsWith("SchoolLibrary.Auth", StringComparison.Ordinal))
                .Select(value => value.Split(';')[0]));
            Assert.NotEmpty(cookie);
            using var forgot = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordDto { Email = "restart@example.com" });
            Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        }
        Assert.NotNull(email.ResetUrl);
        await using (var db = Context()) Assert.NotEmpty(await db.DataProtectionKeys.Select(key => key.Id).ToListAsync());
        using var second = new LibraryApiFactory(connectionString, usePersistentKeys: true);
        using var secondClient = second.CreateHttpsClient();
        secondClient.DefaultRequestHeaders.Add("Cookie", cookie);
        using var me = await secondClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var query = QueryHelpers.ParseQuery(new Uri(email.ResetUrl).Query);
        using var reset = await secondClient.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordDto
        {
            Email = "restart@example.com", Token = query["token"].ToString(),
            NewPassword = "recovered123", ConfirmNewPassword = "recovered123"
        });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var stale = await secondClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, string email, string password, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new LoginDto { Email = email, Password = password });
        Assert.Equal(expected, response.StatusCode);
    }

    private static ApplicationUser NewUser(string email) => new()
    {
        Id = Guid.NewGuid(), Email = email, UserName = email,
        FirstName = "Test", FatherName = "Test", LastName = "User"
    };

    private static async Task<Category> AddCategoryAsync(ApplicationDbContext db)
    {
        var category = new Category { Name = "PostgreSQL probe", CollectionType = ResourceCollectionType.ELibrary };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    private static Resource NewResource(Guid categoryId) => new()
    {
        Title = "PostgreSQL resource", Description = "Isolated PostgreSQL integration test resource.",
        CategoryId = categoryId, CollectionType = ResourceCollectionType.ELibrary,
        Type = ResourceType.ExternalLink, ExternalUrl = "https://example.com",
        AudienceType = ResourceAudienceType.AllStudents, IsPubliclyVisible = true,
        ModerationStatus = ResourceModerationStatus.Approved, CreatedAtUtc = DateTime.UtcNow
    };

    private sealed class RecordingEmailSender : IEmailSender
    {
        public string? ResetUrl { get; private set; }
        public Task SendPasswordResetAsync(string recipientEmail, string resetUrl, CancellationToken cancellationToken = default)
        { ResetUrl = resetUrl; return Task.CompletedTask; }
    }
}

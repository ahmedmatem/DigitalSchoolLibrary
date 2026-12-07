using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SchoolLibrary.Api.Tests.Infrastructure;
using SchoolLibrary.Application.DTOs.AuthDtos;
using SchoolLibrary.Application.DTOs.FileDtos;
using SchoolLibrary.Application.DTOs.ResourceDTOs;
using SchoolLibrary.Application.Interfaces;
using SchoolLibrary.Domain.Constants;
using SchoolLibrary.Domain.Entities;
using SchoolLibrary.Domain.Enums;
using SchoolLibrary.Infrastructure.Data;
using SchoolLibrary.Infrastructure.Identity;
using SchoolLibrary.Infrastructure.Tests.Epub;
using Xunit;

namespace SchoolLibrary.Api.Tests.Controllers;

public class EpubControllerTests
{
    [Fact]
    public async Task HttpCreateModerateRead_DeniesDirectUrlsUntilApproval_AndNeverReturnsR2Url()
    {
        using var root = new LibraryApiFactory();
        var storage = new TestBookStorage();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFileStorageService>(); services.AddSingleton<IFileStorageService>(storage);
        }));
        using var anonymous = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var users = new Dictionary<string, HttpClient>();
        foreach (var role in new[] { RoleConstants.Teacher, RoleConstants.Admin, RoleConstants.Student })
        {
            using var scope = factory.Services.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = role.ToLowerInvariant() + "@epub.example";
            var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Тест", FatherName = "Тест", LastName = role };
            Assert.True((await manager.CreateAsync(user, "test123")).Succeeded);
            Assert.True((await manager.AddToRoleAsync(user, role)).Succeeded);
            var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            var login = await client.PostAsJsonAsync("/api/auth/login", new LoginDto { Email = email, Password = "test123" });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode); users.Add(role, client);
        }
        try
        {
            var category = new Category { Id = Guid.NewGuid(), Name = "Тестови книги", CollectionType = ResourceCollectionType.ELibrary };
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(); db.Categories.Add(category); await db.SaveChangesAsync();
            }
            var model = new CreateResourceDto { Title = "Училищни истории", Description = "Книга на кирилица с две глави и изображение.", CollectionType = ResourceCollectionType.ELibrary, CategoryId = category.Id, Type = ResourceType.Other, AudienceType = ResourceAudienceType.AllStudents, IsPubliclyVisible = true, FileStorageKey = "resources/book.epub", OriginalFileName = "книга.epub", FileContentType = "application/octet-stream", FileSize = storage.Bytes.Length };
            using var created = await users[RoleConstants.Teacher].PostAsJsonAsync("/api/resources", model);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, Guid>>())!["id"];
            foreach (var suffix in new[] { "epub", "manage-epub", "open", "manage-open" })
                Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/resources/{id}/{suffix}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await users[RoleConstants.Student].GetAsync($"/api/resources/{id}/epub")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await users[RoleConstants.Student].GetAsync($"/api/resources/{id}/manage-epub")).StatusCode);
            foreach (var role in new[] { RoleConstants.Teacher, RoleConstants.Admin })
            {
                using var preview = await users[role].GetAsync($"/api/resources/{id}/manage-epub");
                Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
                Assert.Contains("no-store", preview.Headers.CacheControl!.ToString());
                Assert.Equal(2, (await preview.Content.ReadFromJsonAsync<EpubBookDto>())!.Chapters.Count);
            }
            Assert.Equal(HttpStatusCode.NoContent, (await users[RoleConstants.Admin].PostAsJsonAsync($"/api/resources/{id}/approve", new { })).StatusCode);
            var open = await users[RoleConstants.Student].GetFromJsonAsync<ResourceOpenDto>($"/api/resources/{id}/open");
            Assert.Equal("epub", open!.FileFormat); Assert.Equal($"/api/resources/{id}/epub", open.Url);
            var book = await users[RoleConstants.Student].GetFromJsonAsync<EpubBookDto>(open.Url);
            Assert.Contains("data:image/png", book!.Chapters[0].Html);
            Assert.Contains("Заедно", book.Chapters[1].Html);
            // A still-valid direct PUT may replace an R2 object; every read validates a fresh snapshot.
            storage.Bytes = [1, 2, 3];
            Assert.Equal(HttpStatusCode.OK, (await users[RoleConstants.Student].GetAsync(open.Url)).StatusCode);
            // Even the sealed object is checked again on every read as defense in depth.
            storage.ValidatedBytes = [1, 2, 3];
            Assert.Equal(HttpStatusCode.BadRequest, (await users[RoleConstants.Student].GetAsync(open.Url)).StatusCode);
        }
        finally { foreach (var client in users.Values) client.Dispose(); }
    }

    private sealed class TestBookStorage : IFileStorageService
    {
        public byte[] Bytes { get; set; } = EpubFixture.Book();
        public byte[]? ValidatedBytes { get; set; }
        public Task<string> SaveValidatedEpubAsync(byte[] content, CancellationToken ct = default)
        { ValidatedBytes = content.ToArray(); return Task.FromResult("resources/validated/book.epub"); }
        public Task<byte[]> ReadAsync(string key, long maxBytes, CancellationToken ct = default) => Task.FromResult(key == "resources/validated/book.epub" ? ValidatedBytes! : Bytes);
        public Task<bool> ObjectExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(key == "resources/book.epub" || key == "resources/validated/book.epub");
        public Task DeleteAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<PresignedUploadDto> CreateUploadUrlAsync(CreateUploadUrlDto model, CancellationToken ct = default) => throw new InvalidOperationException("Not expected in this integration test");
        public Task<PresignedDownloadDto> CreateDownloadUrlAsync(string key, string? name = null, CancellationToken ct = default, bool forceDownload = true) => throw new InvalidOperationException("The EPUB viewer must never receive a storage bearer URL");
    }
}

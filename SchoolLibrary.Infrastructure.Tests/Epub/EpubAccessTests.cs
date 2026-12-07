using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using SchoolLibrary.Application.Common.Exceptions;
using SchoolLibrary.Application.Common.Interfaces;
using SchoolLibrary.Application.DTOs.ResourceDTOs;
using SchoolLibrary.Application.Interfaces;
using SchoolLibrary.Domain.Constants;
using SchoolLibrary.Domain.Entities;
using SchoolLibrary.Domain.Enums;
using SchoolLibrary.Infrastructure.Data;
using SchoolLibrary.Infrastructure.Epub;
using SchoolLibrary.Infrastructure.Identity;
using SchoolLibrary.Infrastructure.Services;
using Xunit;

namespace SchoolLibrary.Infrastructure.Tests.Epub;

public sealed class EpubAccessTests : IDisposable
{
    private readonly ApplicationDbContext db = new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IFileStorageService> storage = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUserService> user = new();
    private readonly Guid owner = Guid.NewGuid();
    private readonly Resource resource;
    private readonly ResourceService service;

    public EpubAccessTests()
    {
        var category = new Category { Id = Guid.NewGuid(), Name = "Книги", CollectionType = ResourceCollectionType.ELibrary };
        resource = new Resource { Id = Guid.NewGuid(), Title = "Училищни истории", Description = "Тестова книга", CategoryId = category.Id, Category = category, CollectionType = ResourceCollectionType.ELibrary, Type = ResourceType.Other, AudienceType = ResourceAudienceType.AllStudents, FileStorageKey = "resources/book.epub", OriginalFileName = "книга.epub", FileContentType = "application/epub+zip", FileSize = EpubFixture.Book().Length, SubmittedByUserId = owner, ModerationStatus = ResourceModerationStatus.Pending, CreatedAtUtc = DateTime.UtcNow };
        db.Add(category); db.Add(resource); db.SaveChanges();
        storage.Setup(s => s.ObjectExistsAsync(resource.FileStorageKey, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        storage.Setup(s => s.ReadAsync(resource.FileStorageKey, EpubReader.MaxUploadBytes, It.IsAny<CancellationToken>())).ReturnsAsync(() => EpubFixture.Book());
        storage.Setup(s => s.SaveValidatedEpubAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ReturnsAsync("resources/validated/book.epub");
        storage.Setup(s => s.ObjectExistsAsync("resources/validated/book.epub", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        storage.Setup(s => s.ReadAsync("resources/validated/book.epub", EpubReader.MaxUploadBytes, It.IsAny<CancellationToken>())).ReturnsAsync(() => EpubFixture.Book());
        service = new ResourceService(db, storage.Object, user.Object);
    }

    private void As(string role, Guid? id = null)
    {
        user.SetupGet(u => u.IsAuthenticated).Returns(role != "anonymous");
        user.SetupGet(u => u.UserId).Returns(role == "anonymous" ? null : id ?? owner);
        user.Setup(u => u.IsInRole(It.IsAny<string>())).Returns((string name) => name == role);
    }

    [Theory]
    [InlineData("Student", false)]
    [InlineData("Teacher", false)]
    [InlineData("Admin", false)]
    [InlineData("Student", true)]
    public async Task PendingBookCannotBeReadThroughReaderUrl(string role, bool management)
    {
        As(role, Guid.NewGuid());
        Assert.Null(await service.GetEpubAsync(resource.Id, management));
        storage.Verify(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AnotherTeacherCannotReadPendingBookInManagement()
    {
        As(RoleConstants.Teacher, Guid.NewGuid());
        Assert.Null(await service.GetManagementOpenUrlAsync(resource.Id));
        Assert.Null(await service.GetEpubAsync(resource.Id, true));
    }

    [Theory]
    [InlineData("Teacher")]
    [InlineData("Admin")]
    public async Task OwnerAndModeratorCanReadBeforeApproval(string role)
    {
        As(role, role == RoleConstants.Admin ? Guid.NewGuid() : owner);
        var open = await service.GetManagementOpenUrlAsync(resource.Id);
        Assert.Equal("epub", open?.FileFormat);
        Assert.EndsWith("/manage-epub", open?.Url);
        Assert.Equal(2, (await service.GetEpubAsync(resource.Id, true))?.Chapters.Count);
    }

    [Fact]
    public async Task AnonymousDirectReaderRequestIsDenied()
    {
        As("anonymous");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetEpubAsync(resource.Id, false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetEpubAsync(resource.Id, true));
    }

    [Fact]
    public async Task StudentCanReadAfterApprovalButNotAfterArchiving()
    {
        var student = new ApplicationUser { Id = Guid.NewGuid(), FirstName = "Тест", LastName = "Читател" };
        db.Users.Add(student); resource.ModerationStatus = ResourceModerationStatus.Approved; await db.SaveChangesAsync(); As(RoleConstants.Student, student.Id);
        Assert.Equal("epub", (await service.GetOpenUrlAsync(resource.Id))?.FileFormat);
        Assert.NotNull(await service.GetEpubAsync(resource.Id, false));
        resource.IsArchived = true; await db.SaveChangesAsync();
        Assert.Null(await service.GetEpubAsync(resource.Id, false));
    }

    [Fact]
    public async Task MutationAfterValidationCannotBypassReaderOrApproval()
    {
        As(RoleConstants.Admin);
        storage.Setup(s => s.ReadAsync(resource.FileStorageKey!, EpubReader.MaxUploadBytes, It.IsAny<CancellationToken>())).ReturnsAsync(new byte[] { 1, 2, 3 });
        await Assert.ThrowsAsync<ValidationException>(() => service.GetEpubAsync(resource.Id, true));
        await Assert.ThrowsAsync<ValidationException>(() => service.GetManagementOpenUrlAsync(resource.Id));
        await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(resource.Id));
        Assert.Equal(ResourceModerationStatus.Pending, resource.ModerationStatus);
    }

    [Fact]
    public async Task TeacherCreateModerateApproveAndReadUsesExistingFileModel()
    {
        db.Resources.Remove(resource); await db.SaveChangesAsync(); As(RoleConstants.Teacher);
        var model = new CreateResourceDto { Title = resource.Title, Description = resource.Description, CategoryId = resource.CategoryId, CollectionType = ResourceCollectionType.ELibrary, Type = ResourceType.Other, AudienceType = ResourceAudienceType.AllStudents, IsPubliclyVisible = true, FileStorageKey = resource.FileStorageKey, OriginalFileName = resource.OriginalFileName, FileContentType = "application/octet-stream", FileSize = resource.FileSize };
        var id = await service.CreateAsync(model);
        Assert.Equal("application/epub+zip", (await db.Resources.FindAsync(id))!.FileContentType);
        Assert.Equal("resources/validated/book.epub", (await db.Resources.FindAsync(id))!.FileStorageKey);
        Assert.Equal(ResourceModerationStatus.Pending, (await db.Resources.FindAsync(id))!.ModerationStatus);
        As(RoleConstants.Admin, Guid.NewGuid());
        Assert.NotNull(await service.GetEpubAsync(id, true));
        Assert.True(await service.ApproveAsync(id));
        As(RoleConstants.Teacher);
        var book = await service.GetEpubAsync(id, false);
        Assert.NotNull(book);
        var artifacts = Environment.GetEnvironmentVariable("EPUB_ARTIFACT_DIR");
        if (!string.IsNullOrEmpty(artifacts))
        {
            Directory.CreateDirectory(artifacts);
            await File.WriteAllBytesAsync(Path.Combine(artifacts, "cyrillic.epub"), EpubFixture.Book());
            await File.WriteAllTextAsync(Path.Combine(artifacts, "book.json"), JsonSerializer.Serialize(book, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }
    }

    [Fact]
    public async Task InvalidUploadDoesNotCreateAModerationRecord()
    {
        As(RoleConstants.Teacher);
        var before = db.Resources.Count();
        storage.Setup(s => s.ReadAsync(resource.FileStorageKey!, EpubReader.MaxUploadBytes, It.IsAny<CancellationToken>())).ReturnsAsync(new byte[] { 1 });
        var model = new CreateResourceDto { Title = "Повредена книга", Description = "Тест", CategoryId = resource.CategoryId, CollectionType = ResourceCollectionType.ELibrary, Type = ResourceType.Other, AudienceType = ResourceAudienceType.AllStudents, IsPubliclyVisible = true, FileStorageKey = resource.FileStorageKey, OriginalFileName = "bad.epub", FileContentType = "application/zip", FileSize = 1 };
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(model));
        Assert.Equal(before, db.Resources.Count());
    }

    public void Dispose() => db.Dispose();
}

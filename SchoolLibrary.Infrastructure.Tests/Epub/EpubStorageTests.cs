using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Moq;
using SchoolLibrary.Application.Common.Exceptions;
using SchoolLibrary.Application.DTOs.FileDtos;
using SchoolLibrary.Application.Enums;
using SchoolLibrary.Infrastructure.Storage;
using Xunit;

namespace SchoolLibrary.Infrastructure.Tests.Epub;

public class EpubStorageTests
{
    [Fact]
    public async Task UploadUsesCanonicalEpubMimeWithoutTrustingBrowserMime()
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(s => s.GetPreSignedURL(It.Is<GetPreSignedUrlRequest>(r => r.ContentType == "application/epub+zip" && r.Key.EndsWith(".epub")))).Returns("https://test.invalid/upload");
        var service = new R2FileStorageService(s3.Object, Options.Create(new R2StorageOptions()));
        var upload = await service.CreateUploadUrlAsync(new CreateUploadUrlDto { OriginalFileName = "Книга.EPUB", ContentType = "application/octet-stream", FileSize = 100, Kind = StoredFileKind.Resource });
        Assert.Equal("application/epub+zip", upload.ContentType);
        Assert.EndsWith(".epub", upload.StorageKey);
    }

    [Fact]
    public async Task RejectsClaimedOversizedUploadBeforeIssuingUrl()
    {
        var service = new R2FileStorageService(Mock.Of<IAmazonS3>(), Options.Create(new R2StorageOptions()));
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateUploadUrlAsync(new CreateUploadUrlDto { OriginalFileName = "book.epub", ContentType = "application/epub+zip", FileSize = 50L * 1024 * 1024 + 1, Kind = StoredFileKind.Resource }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadChecksActualMetadataAndBytesNotJustUploadHints(bool honestContentLength)
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(s => s.GetObjectAsync("test", "resources/book.epub", It.IsAny<CancellationToken>())).ReturnsAsync(new GetObjectResponse { ContentLength = honestContentLength ? 100 : 1, ResponseStream = new MemoryStream(new byte[100]) });
        var service = new R2FileStorageService(s3.Object, Options.Create(new R2StorageOptions { BucketName = "test" }));
        await Assert.ThrowsAsync<ValidationException>(() => service.ReadAsync("resources/book.epub", 50));
    }
    [Fact]
    public async Task PublishesExactValidatedBytesToANewPrivateKeyWithoutAClientPutUrl()
    {
        var bytes = EpubFixture.Book(); byte[]? stored = null;
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(s => s.PutObjectAsync(It.Is<PutObjectRequest>(r => r.Key.StartsWith("resources/validated/") && r.ContentType == "application/epub+zip" && !r.UseChunkEncoding), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((request, _) => { using var output = new MemoryStream(); request.InputStream.CopyTo(output); stored = output.ToArray(); })
            .ReturnsAsync(new PutObjectResponse());
        var service = new R2FileStorageService(s3.Object, Options.Create(new R2StorageOptions()));
        var key = await service.SaveValidatedEpubAsync(bytes);
        Assert.StartsWith("resources/validated/", key); Assert.EndsWith(".epub", key);
        Assert.Equal(bytes, stored);
    }

}

using SchoolLibrary.Application.DTOs.FileDtos;

namespace SchoolLibrary.Application.Interfaces
{
    public interface IFileStorageService
    {
        Task<PresignedUploadDto> CreateUploadUrlAsync(
            CreateUploadUrlDto model,
            CancellationToken cancellationToken = default);

        Task<PresignedDownloadDto> CreateDownloadUrlAsync(
            string storageKey,
            string? fileName = null,
            CancellationToken cancellationToken = default,
            bool forceDownload = true);

        Task<bool> ObjectExistsAsync(
            string storageKey,
            CancellationToken cancellationToken = default);

        // Bounded server-side read; never trusts the upload's claimed size.
        // Publish only the already-validated snapshot under a key never exposed for client PUT.
        Task<string> SaveValidatedEpubAsync(byte[] content,
            CancellationToken cancellationToken = default);

        Task<byte[]> ReadAsync(string storageKey, long maxBytes,
            CancellationToken cancellationToken = default);

        Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken = default);
    }
}

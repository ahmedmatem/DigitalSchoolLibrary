using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using SchoolLibrary.Application.Common.Exceptions;
using SchoolLibrary.Application.DTOs.FileDtos;
using SchoolLibrary.Application.Enums;
using SchoolLibrary.Application.Interfaces;

namespace SchoolLibrary.Infrastructure.Storage
{
    public sealed class R2FileStorageService : IFileStorageService
    {
        private static readonly HashSet<string> AllowedDocumentExtensions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx", ".txt", ".zip", ".epub"
            };

        private static readonly IReadOnlyDictionary<string, string>
            AllowedVideoContentTypes =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [".mp4"] = "video/mp4",
                    [".webm"] = "video/webm"
                };

        private static readonly HashSet<string> AllowedCoverExtensions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg",  ".jpeg", ".png", ".webp"
            };

        private static readonly HashSet<string> AllowedCoverContentTypes =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "image/jpeg", "image/png", "image/webp"
            };

        private readonly IAmazonS3 s3Client;
        private readonly R2StorageOptions options;

        public R2FileStorageService(
            IAmazonS3 s3Client,
            IOptions<R2StorageOptions> options)
        {
            this.s3Client = s3Client;
            this.options = options.Value;
        }

        public Task<PresignedUploadDto> CreateUploadUrlAsync(
            CreateUploadUrlDto model,
            CancellationToken cancellationToken = default)
        {
            ValidateUpload(model);

            var extension = Path
                .GetExtension(model.OriginalFileName)
                .ToLowerInvariant();

            if (extension == ".epub") model.ContentType = "application/epub+zip";

            var folder = model.Kind switch
            {
                StoredFileKind.Resource => "resources",
                StoredFileKind.Cover => "covers",
                _ => throw new ValidationException("Невалиден вид на файла.")
            };

            var now = DateTime.UtcNow;

            var storageKey =
                $"{folder}/{now:yyyy/MM}/{Guid.NewGuid():N}{extension}";

            var expiresAtUtc = now.AddMinutes(
                options.UploadUrlExpirationMinutes);

            var request = new GetPreSignedUrlRequest
            {
                BucketName = options.BucketName,
                Key = storageKey,
                Verb = HttpVerb.PUT,
                ContentType = model.ContentType,
                Expires = expiresAtUtc
            };

            var uploadUrl = s3Client.GetPreSignedURL(request);

            return Task.FromResult(new PresignedUploadDto
            {
                UploadUrl = uploadUrl,
                StorageKey = storageKey,
                ContentType = model.ContentType,
                ExpiresAtUtc = expiresAtUtc
            });
        }

        public Task<PresignedDownloadDto> CreateDownloadUrlAsync(
            string storageKey,
            string? downloadFileName = null,
            CancellationToken cancellationToken = default,
            bool forceDownload = true)
        {
            if (string.IsNullOrWhiteSpace(storageKey))
            {
                throw new ValidationException("Липсва ключ на файла.");
            }

            var expiresAtUtc = DateTime.UtcNow.AddMinutes(
                options.DownloadUrlExpirationMinutes);

            var request = new GetPreSignedUrlRequest
            {
                BucketName = options.BucketName,
                Key = storageKey,
                Verb = HttpVerb.GET,
                Expires = expiresAtUtc
            };

            if (!string.IsNullOrWhiteSpace(downloadFileName))
            {
                var safeName = downloadFileName.Replace("\"", string.Empty);

                request.ResponseHeaderOverrides =
                    new ResponseHeaderOverrides
                    {
                        ContentDisposition =
                            $"{(forceDownload ? "attachment" : "inline")}; filename=\"{safeName}\""
                    };
            }

            var downloadUrl = s3Client.GetPreSignedURL(request);

            return Task.FromResult(new PresignedDownloadDto
            {
                DownloadUrl = downloadUrl,
                ExpiresAtUtc = expiresAtUtc
            });
        }

        public async Task<bool> ObjectExistsAsync(
            string storageKey,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await s3Client.GetObjectMetadataAsync(
                    new GetObjectMetadataRequest
                    {
                        BucketName = options.BucketName,
                        Key = storageKey
                    },
                    cancellationToken);

                return true;
            }
            catch (AmazonS3Exception exception)
                when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return false;
            }
        }

        public async Task<string> SaveValidatedEpubAsync(byte[] content,
            CancellationToken cancellationToken = default)
        {
            var key = $"resources/validated/{Guid.NewGuid():N}.epub";
            using var stream = new MemoryStream(content, false);
            await s3Client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = options.BucketName,
                Key = key,
                InputStream = stream,
                ContentType = "application/epub+zip",
                // R2 supports signed requests but not every AWS checksum streaming mode.
                UseChunkEncoding = false,
                DisablePayloadSigning = true,
                DisableDefaultChecksumValidation = true
            }, cancellationToken);
            return key;
        }

        public async Task<byte[]> ReadAsync(string storageKey, long maxBytes,
            CancellationToken cancellationToken = default)
        {
            using var response = await s3Client.GetObjectAsync(options.BucketName, storageKey, cancellationToken);
            if (response.ContentLength > maxBytes)
                throw new ValidationException("EPUB файлът надвишава максималния размер от 50 MB.");
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await response.ResponseStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (output.Length + read > maxBytes)
                    throw new ValidationException("EPUB файлът надвишава максималния размер от 50 MB.");
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
            return output.ToArray();
        }

        public async Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(storageKey))
            {
                return;
            }

            await s3Client.DeleteObjectAsync(
                new DeleteObjectRequest
                {
                    BucketName = options.BucketName,
                    Key = storageKey
                },
                cancellationToken);
        }

        private void ValidateUpload(CreateUploadUrlDto model)
        {
            var extension = Path.GetExtension(model.OriginalFileName);

            if (string.IsNullOrWhiteSpace(extension))
            {
                throw new ValidationException("Файлът няма валидно разширение.");
            }

            switch (model.Kind)
            {
                case StoredFileKind.Resource:
                    if (extension.Equals(".epub", StringComparison.OrdinalIgnoreCase))
                    {
                        if (model.FileSize <= 0 || model.FileSize > Math.Min(options.MaxResourceFileSizeBytes, 50L * 1024 * 1024))
                            throw new ValidationException("EPUB файлът надвишава максималния размер от 50 MB.");
                        break;
                    }
                    if (AllowedVideoContentTypes.TryGetValue(
                            extension,
                            out var expectedVideoContentType))
                    {
                        if (!string.Equals(
                                model.ContentType,
                                expectedVideoContentType,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            throw new ValidationException(
                                "Видео файлът трябва да бъде MP4 или WebM с валиден MIME тип.");
                        }

                        if (model.FileSize >
                            options.MaxVideoFileSizeBytes)
                        {
                            throw new ValidationException(
                                "Видео файлът надвишава максималния размер от 250 MB.");
                        }

                        break;
                    }

                    if (!AllowedDocumentExtensions.Contains(extension) ||
                        model.ContentType.StartsWith(
                            "video/",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ValidationException("Този формат на учебен ресурс не е разрешен.");
                    }

                    if (model.FileSize >
                        options.MaxResourceFileSizeBytes)
                    {
                        throw new ValidationException("Учебният файл надвишава максималния размер.");
                    }

                    break;

                case StoredFileKind.Cover:
                    if (!AllowedCoverExtensions.Contains(extension) ||
                        !AllowedCoverContentTypes.Contains(
                            model.ContentType))
                    {
                        throw new ValidationException("Корицата трябва да бъде JPG, PNG или WebP.");
                    }

                    if (model.FileSize >
                        options.MaxCoverFileSizeBytes)
                    {
                        throw new ValidationException("Изображението надвишава максималния размер.");
                    }

                    break;

                default:
                    throw new ValidationException("Невалиден вид на файла.");
            }
        }
    }
}

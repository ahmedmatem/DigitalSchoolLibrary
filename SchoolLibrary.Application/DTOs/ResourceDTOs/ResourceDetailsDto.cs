using SchoolLibrary.Domain.Enums;
using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Application.DTOs.ResourceDTOs
{
    public class ResourceDetailsDto
    {
        public Guid Id { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string? Author { get; set; }

        public ResourceCollectionType CollectionType { get; set; }

        public ResourceType Type { get; set; }

        public string? FileFormat => string.Equals(Path.GetExtension(FileStorageKey), ".epub", StringComparison.OrdinalIgnoreCase) ? "epub" : null;

        public string? FileStorageKey { get; set; }

        public string? OriginalFileName { get; set; }

        public string? FileContentType { get; set; }

        public long? FileSize { get; set; }

        public string? CoverStorageKey { get; set; }

        public string? ExternalUrl { get; set; }

        public Guid? SubjectId { get; set; }

        public string? SubjectName { get; set; }

        public Guid CategoryId { get; set; }

        public string CategoryName { get; set; } = string.Empty;

        public ResourceAudienceType AudienceType { get; set; }

        public bool IsPubliclyVisible { get; set; }

        public IReadOnlyCollection<int> GradeLevelIds { get; set; }
            = Array.Empty<int>();

        public IReadOnlyCollection<Guid> SchoolClassIds { get; set; }
            = Array.Empty<Guid>();

        public DateTime CreatedAtUtc { get; set; }

        public DateTime? UpdatedAtUtc { get; set; }

        public ResourceModerationStatus ModerationStatus { get; set; }

        public Guid SubmittedByUserId { get; set; }

        public string SubmittedByName { get; set; } = string.Empty;

        public DateTime SubmittedAtUtc { get; set; }

        public Guid? ReviewedByUserId { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }

        public string? RejectionReason { get; set; }
    }
}

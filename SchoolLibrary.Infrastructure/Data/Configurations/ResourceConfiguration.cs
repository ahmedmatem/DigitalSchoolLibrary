using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolLibrary.Domain.Entities;
using SchoolLibrary.Domain.Enums;
using SchoolLibrary.Infrastructure.Identity;
using System;
using System.Collections.Generic;
using System.Text;

using static SchoolLibrary.Domain.Constants.ResourceConstants;

namespace SchoolLibrary.Infrastructure.Data.Configurations
{
    public class ResourceConfiguration : IEntityTypeConfiguration<Resource>
    {
        public void Configure(EntityTypeBuilder<Resource> builder)
        {
            builder.HasKey(r => r.Id);

            builder
                .Property(r => r.Title)
                .IsRequired()
                .HasMaxLength(TitleMaxLength);

            builder
                .Property(r => r.Description)
                .IsRequired()
                .HasMaxLength(DescriptionMaxLength);

            builder
                .Property(r => r.Author)
                .HasMaxLength(AuthorMaxLength);

            builder.Property(resource => resource.IsPubliclyVisible)
                .HasDefaultValue(true)
                .IsRequired();

            builder.Property(resource => resource.FileStorageKey)
                .HasMaxLength(500);

            builder.Property(resource => resource.OriginalFileName)
                .HasMaxLength(255);

            builder.Property(resource => resource.FileContentType)
                .HasMaxLength(150);

            builder.Property(resource => resource.CoverStorageKey)
                .HasMaxLength(500);

            builder
                .Property(r => r.ExternalUrl)
                .HasMaxLength(2000);

            builder
                .Property(r => r.CollectionType)
                // Zero is not a valid collection type; it means the SQL default should apply.
                .HasSentinel((ResourceCollectionType)0)
                .HasDefaultValue(ResourceCollectionType.EducationalResources)
                .IsRequired();

            builder.HasIndex(r => r.CollectionType);

            builder
                .Property(r => r.Type)
                .IsRequired();

            builder
                .Property(r => r.CreatedAtUtc)
                .IsRequired();

            builder
                .Property(resource => resource.IsArchived)
                .IsRequired()
                .HasDefaultValue(false);

            builder.HasIndex(resource => resource.IsArchived);

            builder
                .HasOne(r => r.Subject)
                .WithMany(s => s.Resources)
                .HasForeignKey(r => r.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);

            builder
                .HasOne(r => r.Category)
                .WithMany(c => c.Resources)
                .HasForeignKey(r => r.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property(resource => resource.ModerationStatus)
                .IsRequired();

            builder.Property(resource => resource.RejectionReason)
                .HasMaxLength(1000);

            builder.HasIndex(resource => resource.ModerationStatus);

            builder.HasIndex(resource => resource.SubmittedByUserId);

            builder.HasIndex(resource => resource.ReviewedByUserId);

            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(resource => resource.SubmittedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(resource => resource.ReviewedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Resources_CollectionSubject",
                    "(\"CollectionType\" = 1 AND \"SubjectId\" IS NOT NULL) OR " +
                    "(\"CollectionType\" = 2 AND \"SubjectId\" IS NULL)");

                table.HasCheckConstraint(
                    "CK_Resources_ELibraryVisibility",
                    "\"CollectionType\" <> 2 OR " +
                    "(\"AudienceType\" = 1 AND \"IsPubliclyVisible\" = TRUE)");
            });
        }
    }
}

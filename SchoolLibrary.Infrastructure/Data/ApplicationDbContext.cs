using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Domain.Entities;
using SchoolLibrary.Infrastructure.Data.Seed;
using SchoolLibrary.Infrastructure.Identity;
using System;
using System.Collections.Generic;
using System.Text;

namespace SchoolLibrary.Infrastructure.Data
{
    public class ApplicationDbContext : IdentityDbContext<
        ApplicationUser,
        IdentityRole<Guid>,
        Guid>, IDataProtectionKeyContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }

        public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

        public DbSet<Resource> Resources => Set<Resource>();

        public DbSet<Subject> Subjects => Set<Subject>();

        public DbSet<Category> Categories => Set<Category>();

        public DbSet<GradeLevel> GradeLevels => Set<GradeLevel>();

        public DbSet<SchoolClass> SchoolClasses => Set<SchoolClass>();

        public DbSet<ResourceGradeLevel> ResourceGradeLevels => Set<ResourceGradeLevel>();

        public DbSet<ResourceSchoolClass> ResourceSchoolClasses => Set<ResourceSchoolClass>();

        public DbSet<SavedResource> SavedResources => Set<SavedResource>();

        public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(ApplicationDbContext).Assembly);

            modelBuilder.SeedInitialData();
        }
    }
}

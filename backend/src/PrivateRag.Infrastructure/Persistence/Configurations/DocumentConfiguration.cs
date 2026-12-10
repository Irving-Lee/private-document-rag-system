using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

namespace PrivateRag.Infrastructure.Persistence.Configurations;

public sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("documents");

        builder.HasKey(document => document.Id);

        builder.Property(document => document.OriginalFileName)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(document => document.StoredFileName)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(document => document.ContentType)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(document => document.Extension)
            .IsRequired()
            .HasMaxLength(16);

        builder.Property(document => document.FileSizeBytes)
            .IsRequired();

        builder.Property(document => document.StoragePath)
            .IsRequired()
            .HasMaxLength(1024);

        builder.Property(document => document.Status)
            .IsRequired()
            .HasMaxLength(32)
            .HasConversion<string>();

        builder.Property(document => document.ErrorMessage)
            .HasMaxLength(2000);

        builder.Property(document => document.CreatedAtUtc)
            .IsRequired();

        builder.Property(document => document.UpdatedAtUtc);

        builder.Property(document => document.ProcessedAtUtc);

        builder.HasIndex(document => document.CreatedAtUtc);

        builder.HasOne(document => document.Content)
            .WithOne(content => content.Document)
            .HasForeignKey<DocumentContent>(content => content.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public const string ContentHashIndexName = "ux_documents_content_hash";

    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("documents");

        builder.HasKey(document => document.Id);

        builder.Property(document => document.Id).HasColumnName("id");
        builder.Property(document => document.OriginalFileName).HasColumnName("original_file_name").IsRequired().HasMaxLength(512);
        builder.Property(document => document.StoredFileName).HasColumnName("stored_file_name").IsRequired().HasMaxLength(256);
        builder.Property(document => document.ContentHash).HasColumnName("content_hash").IsRequired().HasMaxLength(64);
        builder.Property(document => document.ContentType).HasColumnName("content_type").IsRequired().HasMaxLength(128);
        builder.Property(document => document.Extension).HasColumnName("extension").IsRequired().HasMaxLength(16);
        builder.Property(document => document.FileSizeBytes).HasColumnName("file_size_bytes").IsRequired();
        builder.Property(document => document.DocType).HasColumnName("doc_type").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(document => document.Tags).HasColumnName("tags").HasColumnType("text[]").IsRequired();
        builder.Property(document => document.DocumentDate).HasColumnName("document_date");
        builder.Property(document => document.PageCount).HasColumnName("page_count").IsRequired();
        builder.Property(document => document.ChunkCount).HasColumnName("chunk_count").IsRequired();
        builder.Property(document => document.EmbeddedChunkCount).HasColumnName("embedded_chunk_count").IsRequired();
        builder.Property(document => document.EmbeddingModelId).HasColumnName("embedding_model_id").HasMaxLength(128);
        builder.Property(document => document.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(document => document.ErrorMessage).HasColumnName("error_message").HasMaxLength(2000);
        builder.Property(document => document.QuarantineReason).HasColumnName("quarantine_reason").HasMaxLength(2000);
        builder.Property(document => document.Warning).HasColumnName("warning").HasMaxLength(Document.MaxWarningLength);

        builder.Property(document => document.CloudAllowed).HasColumnName("cloud_allowed").IsRequired();
        builder.Property(document => document.Version).HasColumnName("version").HasDefaultValue(1).IsRequired();
        builder.Property(document => document.SupersededById).HasColumnName("superseded_by_id");
        builder.Property(document => document.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(document => document.UpdatedAtUtc).HasColumnName("updated_at_utc");
        builder.Property(document => document.ProcessedAtUtc).HasColumnName("processed_at_utc");

        builder.HasIndex(document => document.CreatedAtUtc).HasDatabaseName("ix_documents_created_at_utc");
        builder.HasIndex(document => document.ContentHash).IsUnique().HasDatabaseName(ContentHashIndexName);
        builder.HasIndex(document => document.OriginalFileName).HasDatabaseName("ix_documents_original_file_name");
        // A version chain never loops back on itself (the replacement is a different row).
        builder.HasOne<Document>()
            .WithOne()
            .HasForeignKey<Document>(document => document.SupersededById)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(document => document.Tags).HasDatabaseName("ix_documents_tags").HasMethod("gin");

        builder.HasMany(document => document.Pages)
            .WithOne(page => page.Document)
            .HasForeignKey(page => page.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(document => document.Chunks)
            .WithOne(chunk => chunk.Document)
            .HasForeignKey(chunk => chunk.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Metadata
            .FindNavigation(nameof(Document.Pages))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);
        builder.Metadata
            .FindNavigation(nameof(Document.Chunks))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);
    }
}

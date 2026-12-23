namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class QueryAuditConfiguration : IEntityTypeConfiguration<QueryAudit>
{
    public void Configure(EntityTypeBuilder<QueryAudit> builder)
    {
        builder.ToTable("query_audit");

        builder.HasKey(audit => audit.Id);
        builder.Property(audit => audit.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(audit => audit.TimestampUtc).HasColumnName("timestamp_utc").IsRequired();
        builder.Property(audit => audit.ConversationId).HasColumnName("conversation_id");
        builder.Property(audit => audit.Question).HasColumnName("question").HasMaxLength(QueryAudit.MaxQuestionLength).IsRequired();
        builder.Property(audit => audit.FiltersJson).HasColumnName("filters").HasColumnType("jsonb").IsRequired();
        builder.Property(audit => audit.RetrievedChunkIdsJson).HasColumnName("retrieved_chunk_ids").HasColumnType("jsonb").IsRequired();
        builder.Property(audit => audit.ModelUsed).HasColumnName("model_used").HasMaxLength(128).IsRequired();
        builder.Property(audit => audit.WasCloudCall).HasColumnName("was_cloud_call").IsRequired();
        builder.Property(audit => audit.SearchMode).HasColumnName("search_mode").HasMaxLength(32).IsRequired();
        builder.Property(audit => audit.Found).HasColumnName("found").IsRequired();
        builder.Ignore(audit => audit.RetrievedChunkIds);

        builder.HasIndex(audit => audit.TimestampUtc).HasDatabaseName("ix_query_audit_timestamp");

        builder.HasMany(audit => audit.Documents)
            .WithOne(link => link.QueryAudit)
            .HasForeignKey(link => link.QueryAuditId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Metadata.FindNavigation(nameof(QueryAudit.Documents))!.SetPropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class QueryAuditDocumentConfiguration : IEntityTypeConfiguration<QueryAuditDocument>
{
    public void Configure(EntityTypeBuilder<QueryAuditDocument> builder)
    {
        builder.ToTable("query_audit_documents");

        builder.HasKey(link => new { link.QueryAuditId, link.DocumentId });
        builder.Property(link => link.QueryAuditId).HasColumnName("query_audit_id");
        builder.Property(link => link.DocumentId).HasColumnName("document_id");

        builder.HasIndex(link => link.DocumentId).HasDatabaseName("ix_query_audit_documents_document");
    }
}

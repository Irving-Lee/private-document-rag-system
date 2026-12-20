namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("document_chunks");

        builder.HasKey(chunk => chunk.Id);

        builder.Property(chunk => chunk.Id).HasColumnName("id");
        builder.Property(chunk => chunk.DocumentId).HasColumnName("document_id").IsRequired();
        builder.Property(chunk => chunk.ChunkIndex).HasColumnName("chunk_index").IsRequired();
        builder.Property(chunk => chunk.TextContent).HasColumnName("text_content").IsRequired();
        builder.Property(chunk => chunk.CharacterCount).HasColumnName("character_count").IsRequired();
        builder.Property(chunk => chunk.StartOffset).HasColumnName("start_offset").IsRequired();
        builder.Property(chunk => chunk.EndOffset).HasColumnName("end_offset").IsRequired();
        builder.Property(chunk => chunk.PageStart).HasColumnName("page_start").IsRequired();
        builder.Property(chunk => chunk.PageEnd).HasColumnName("page_end").IsRequired();
        builder.Property(chunk => chunk.SectionPath).HasColumnName("section_path").HasMaxLength(512);
        builder.Property(chunk => chunk.TokenCount).HasColumnName("token_count");
        builder.Property(chunk => chunk.ContextHeader).HasColumnName("context_header").HasMaxLength(1024);
        builder.Property(chunk => chunk.EmbeddedTextHash).HasColumnName("embedded_text_hash").HasMaxLength(64);
        builder.Property(chunk => chunk.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(chunk => new { chunk.DocumentId, chunk.ChunkIndex })
            .IsUnique()
            .HasDatabaseName("ux_document_chunks_document_id_chunk_index");

        builder.HasOne(chunk => chunk.Document)
            .WithMany(document => document.Chunks)
            .HasForeignKey(chunk => chunk.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

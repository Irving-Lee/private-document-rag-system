using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

namespace PrivateRag.Infrastructure.Persistence.Configurations;

public sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("document_chunks");

        builder.HasKey(chunk => chunk.Id);

        builder.Property(chunk => chunk.Id)
            .HasColumnName("id");

        builder.Property(chunk => chunk.DocumentId)
            .HasColumnName("document_id")
            .IsRequired();

        builder.Property(chunk => chunk.ChunkIndex)
            .HasColumnName("chunk_index")
            .IsRequired();

        builder.Property(chunk => chunk.TextContent)
            .HasColumnName("text_content")
            .IsRequired();

        builder.Property(chunk => chunk.CharacterCount)
            .HasColumnName("character_count")
            .IsRequired();

        builder.Property(chunk => chunk.StartCharacterIndex)
            .HasColumnName("start_character_index")
            .IsRequired();

        builder.Property(chunk => chunk.EndCharacterIndex)
            .HasColumnName("end_character_index")
            .IsRequired();

        builder.Property(chunk => chunk.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(chunk => chunk.DocumentId)
            .HasDatabaseName("ix_document_chunks_document_id");

        builder.HasIndex(chunk => new { chunk.DocumentId, chunk.ChunkIndex })
            .IsUnique()
            .HasDatabaseName("ux_document_chunks_document_id_chunk_index");

        builder.HasOne(chunk => chunk.Document)
            .WithMany(document => document.Chunks)
            .HasForeignKey(chunk => chunk.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

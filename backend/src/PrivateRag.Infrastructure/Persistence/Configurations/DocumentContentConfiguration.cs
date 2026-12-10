using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

namespace PrivateRag.Infrastructure.Persistence.Configurations;

public sealed class DocumentContentConfiguration : IEntityTypeConfiguration<DocumentContent>
{
    public void Configure(EntityTypeBuilder<DocumentContent> builder)
    {
        builder.ToTable("document_content");

        builder.HasKey(content => content.DocumentId);

        builder.Property(content => content.ExtractedText)
            .IsRequired();

        builder.Property(content => content.CreatedAtUtc)
            .IsRequired();
    }
}

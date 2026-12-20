namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class DocumentPageConfiguration : IEntityTypeConfiguration<DocumentPage>
{
    public void Configure(EntityTypeBuilder<DocumentPage> builder)
    {
        builder.ToTable("document_pages");

        builder.HasKey(page => new { page.DocumentId, page.PageNumber });

        builder.Property(page => page.DocumentId).HasColumnName("document_id");
        builder.Property(page => page.PageNumber).HasColumnName("page_number");
        builder.Property(page => page.ExtractedText).HasColumnName("extracted_text").IsRequired();
        builder.Property(page => page.ExtractionMethod).HasColumnName("extraction_method").HasMaxLength(16).HasConversion<string>().IsRequired();
        builder.Property(page => page.OcrConfidence).HasColumnName("ocr_confidence");

        builder.HasOne(page => page.Document)
            .WithMany(document => document.Pages)
            .HasForeignKey(page => page.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

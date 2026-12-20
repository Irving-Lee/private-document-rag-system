namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class EmbeddingModelConfiguration : IEntityTypeConfiguration<EmbeddingModel>
{
    public void Configure(EntityTypeBuilder<EmbeddingModel> builder)
    {
        builder.ToTable("embedding_models");

        builder.HasKey(model => model.ModelId);

        builder.Property(model => model.ModelId).HasColumnName("model_id").HasMaxLength(128);
        builder.Property(model => model.Provider).HasColumnName("provider").HasMaxLength(64).IsRequired();
        builder.Property(model => model.Dimensions).HasColumnName("dimensions").IsRequired();
        builder.Property(model => model.Normalization).HasColumnName("normalization").HasMaxLength(32).IsRequired();
        builder.Property(model => model.CreatedAt).HasColumnName("created_at").IsRequired();
    }
}

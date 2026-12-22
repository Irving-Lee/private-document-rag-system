namespace PrivateRag.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrivateRag.Domain.Entities;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");

        builder.HasKey(conversation => conversation.Id);
        builder.Property(conversation => conversation.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(conversation => conversation.Title).HasColumnName("title").HasMaxLength(80).IsRequired();
        builder.Property(conversation => conversation.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(conversation => conversation.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.HasIndex(conversation => conversation.UpdatedAt);

        builder.HasMany(conversation => conversation.Messages)
            .WithOne(message => message.Conversation)
            .HasForeignKey(message => message.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Metadata.FindNavigation(nameof(Conversation.Messages))!.SetPropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.ToTable("conversation_messages");

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(message => message.ConversationId).HasColumnName("conversation_id").IsRequired();
        builder.Property(message => message.Position).HasColumnName("position").IsRequired();
        builder.Property(message => message.Role).HasColumnName("role").HasMaxLength(16).IsRequired();
        builder.Property(message => message.Content).HasColumnName("content").IsRequired();
        builder.Property(message => message.SearchQuery).HasColumnName("search_query").HasMaxLength(500);
        builder.Property(message => message.Found).HasColumnName("found").IsRequired();
        builder.Property(message => message.Model).HasColumnName("model").HasMaxLength(128);
        builder.Property(message => message.TookMs).HasColumnName("took_ms");
        builder.Property(message => message.SourcesJson).HasColumnName("sources").HasColumnType("jsonb").IsRequired();
        builder.Property(message => message.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Ignore(message => message.IsUser);

        builder.HasIndex(message => new { message.ConversationId, message.Position }).IsUnique();
    }
}

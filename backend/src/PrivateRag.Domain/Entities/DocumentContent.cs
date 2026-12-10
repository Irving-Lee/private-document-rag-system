namespace PrivateRag.Domain.Entities;

public class DocumentContent
{
    public Guid DocumentId { get; set; }
    public string ExtractedText { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Document? Document { get; set; }
}

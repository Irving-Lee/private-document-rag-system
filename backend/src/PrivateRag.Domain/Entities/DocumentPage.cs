namespace PrivateRag.Domain.Entities;

using PrivateRag.Domain.Enums;

/// <summary>
/// Extracted text for a single page of a document. Page numbers are 1-based.
/// Text files are stored as a single page.
/// </summary>
public sealed class DocumentPage
{
    private DocumentPage()
    {
    }

    public DocumentPage(
        Guid documentId,
        int pageNumber,
        string extractedText,
        ExtractionMethod extractionMethod,
        double? ocrConfidence = null)
    {
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("Document id cannot be empty.", nameof(documentId));
        }

        if (pageNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be 1 or greater.");
        }

        ArgumentNullException.ThrowIfNull(extractedText);

        DocumentId = documentId;
        PageNumber = pageNumber;
        ExtractedText = extractedText;
        ExtractionMethod = extractionMethod;
        OcrConfidence = ocrConfidence;
    }

    public Guid DocumentId { get; private set; }

    public int PageNumber { get; private set; }

    public string ExtractedText { get; private set; } = string.Empty;

    public ExtractionMethod ExtractionMethod { get; private set; }

    public double? OcrConfidence { get; private set; }

    public Document Document { get; private set; } = null!;
}

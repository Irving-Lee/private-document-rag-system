namespace PrivateRag.Application.Configuration;

/// <summary>
/// Bound from the "Ocr" configuration section (ADR-0013). OCR runs locally with the
/// Tesseract command-line tool; pages of a PDF that have less than
/// <see cref="MinTextCharacters"/> characters in their text layer are rendered and OCR'd.
/// </summary>
public sealed class OcrOptions
{
    public const string SectionName = "Ocr";

    public const int DefaultRenderDpi = 200;
    public const int DefaultMinTextCharacters = 20;
    public const int DefaultTimeoutSecondsPerPage = 120;
    public const int DefaultMaxPages = 300;
    public const int DefaultLowConfidenceThreshold = 60;
    public const double DefaultTableCellGapRatio = 0.025;
    public const int DefaultMaxTableColumns = 8;
    public const int DefaultMaxTableRows = 100;

    /// <summary>Maximum length of the stored document warning (database column is 500).</summary>
    public const int MaxWarningLength = 500;

    /// <summary>Image formats accepted as one-page OCR documents.</summary>
    public static readonly IReadOnlyList<string> ImageExtensions = [".png", ".jpg", ".jpeg"];

    public bool Enabled { get; set; } = true;

    /// <summary>Tesseract executable; a bare name is looked up on PATH.</summary>
    public string ExecutablePath { get; set; } = "tesseract";

    /// <summary>Tesseract language data to load, e.g. "eng" or "eng+deu".</summary>
    public string Languages { get; set; } = "eng";

    /// <summary>Tesseract page segmentation mode; 6 = one uniform block of text.</summary>
    public int PageSegmentationMode { get; set; } = 6;

    /// <summary>Resolution used to render PDF pages before OCR.</summary>
    public int RenderDpi { get; set; } = DefaultRenderDpi;

    /// <summary>Pages with fewer non-whitespace characters than this are OCR'd.</summary>
    public int MinTextCharacters { get; set; } = DefaultMinTextCharacters;

    public int TimeoutSecondsPerPage { get; set; } = DefaultTimeoutSecondsPerPage;

    /// <summary>Documents with more pages are failed instead of OCR'd page by page.</summary>
    public int MaxPages { get; set; } = DefaultMaxPages;

    /// <summary>An OCR page whose mean word confidence is below this (0–100) raises a document warning.</summary>
    public double LowConfidenceThreshold { get; set; } = DefaultLowConfidenceThreshold;

    public bool TableDetectionEnabled { get; set; } = true;

    /// <summary>A horizontal gap this large (as a fraction of the page width) separates table cells.</summary>
    public double TableCellGapRatio { get; set; } = DefaultTableCellGapRatio;

    public int MaxTableColumns { get; set; } = DefaultMaxTableColumns;

    public int MaxTableRows { get; set; } = DefaultMaxTableRows;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ExecutablePath))
        {
            throw new InvalidOperationException("Ocr executable path must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(Languages))
        {
            throw new InvalidOperationException("Ocr languages must not be empty.");
        }

        if (PageSegmentationMode is < 0 or > 13)
        {
            throw new InvalidOperationException("Ocr page segmentation mode must be between 0 and 13.");
        }

        if (RenderDpi is < 72 or > 600)
        {
            throw new InvalidOperationException("Ocr render DPI must be between 72 and 600.");
        }

        if (MinTextCharacters < 0)
        {
            throw new InvalidOperationException("Ocr minimum text characters must not be negative.");
        }

        if (TimeoutSecondsPerPage is < 1 or > 3600)
        {
            throw new InvalidOperationException("Ocr timeout per page must be between 1 and 3600 seconds.");
        }

        if (MaxPages is < 1 or > 10000)
        {
            throw new InvalidOperationException("Ocr max pages must be between 1 and 10000.");
        }

        if (LowConfidenceThreshold is < 0 or > 100)
        {
            throw new InvalidOperationException("Ocr low confidence threshold must be between 0 and 100.");
        }

        if (TableCellGapRatio is < 0.005 or > 0.2)
        {
            throw new InvalidOperationException("Ocr table cell gap ratio must be between 0.005 and 0.2.");
        }

        if (MaxTableColumns is < 2 or > 20)
        {
            throw new InvalidOperationException("Ocr max table columns must be between 2 and 20.");
        }

        if (MaxTableRows is < 1 or > 1000)
        {
            throw new InvalidOperationException("Ocr max table rows must be between 1 and 1000.");
        }
    }
}

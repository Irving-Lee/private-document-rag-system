namespace PrivateRag.Application.Search;

/// <summary>Bound from the "Search" configuration section (ADR-0009).</summary>
public sealed class SearchOptions
{
    public const string SectionName = "Search";

    /// <summary>Text search configuration of <c>document_chunks.search_vector</c>. Changing it needs a migration.</summary>
    public const string SupportedKeywordLanguage = "english";

    /// <summary>Top-N chunks by cosine distance handed to rank fusion.</summary>
    public int VectorCandidates { get; set; } = 50;

    /// <summary>Top-N chunks by <c>ts_rank</c> handed to rank fusion.</summary>
    public int KeywordCandidates { get; set; } = 50;

    /// <summary>RRF constant: score = Σ 1 / (k + rank). 60 is the original paper's value.</summary>
    public int RrfK { get; set; } = 60;

    public int DefaultTop { get; set; } = 10;

    /// <summary>Largest <c>top</c> a client can ask for.</summary>
    public int MaxTop { get; set; } = 50;

    public int MaxQueryLength { get; set; } = 500;

    /// <summary>Maximum characters in a result snippet.</summary>
    public int SnippetLength { get; set; } = 300;

    public string KeywordLanguage { get; set; } = SupportedKeywordLanguage;

    public void Validate()
    {
        if (VectorCandidates is < 1 or > 1000)
        {
            throw new InvalidOperationException("Search vector candidates must be between 1 and 1000.");
        }

        if (KeywordCandidates is < 1 or > 1000)
        {
            throw new InvalidOperationException("Search keyword candidates must be between 1 and 1000.");
        }

        if (RrfK is < 1 or > 1000)
        {
            throw new InvalidOperationException("Search RRF k must be between 1 and 1000.");
        }

        if (MaxTop is < 1 or > 200)
        {
            throw new InvalidOperationException("Search max top must be between 1 and 200.");
        }

        if (DefaultTop < 1 || DefaultTop > MaxTop)
        {
            throw new InvalidOperationException("Search default top must be between 1 and the max top.");
        }

        if (MaxQueryLength is < 1 or > 5000)
        {
            throw new InvalidOperationException("Search max query length must be between 1 and 5000.");
        }

        if (SnippetLength is < 50 or > 2000)
        {
            throw new InvalidOperationException("Search snippet length must be between 50 and 2000.");
        }

        if (!string.Equals(KeywordLanguage, SupportedKeywordLanguage, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Search keyword language must be '{SupportedKeywordLanguage}': document_chunks.search_vector is built with it (ADR-0009, D1).");
        }
    }
}

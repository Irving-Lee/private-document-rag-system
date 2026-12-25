namespace PrivateRag.Application.Chat;

using PrivateRag.Application.Search;

/// <summary>A question with the same optional filters as search (ADR-0010).</summary>
public sealed record AnswerRequest(
    string? Question,
    int? Top = null,
    IReadOnlyList<string>? DocTypes = null,
    IReadOnlyList<string>? Tags = null,
    DateOnly? DocumentDateFrom = null,
    DateOnly? DocumentDateTo = null)
{
    public SearchRequest ToSearchRequest(int top) =>
        new(Question, top, DocTypes, Tags, DocumentDateFrom, DocumentDateTo);
}

/// <summary>A cited source. <see cref="Number"/> is the marker used in the answer text (<c>[1]</c>).</summary>
public sealed record AnswerSourceDto(
    int Number,
    Guid ChunkId,
    Guid DocumentId,
    string DocumentName,
    string DocType,
    int PageStart,
    int PageEnd,
    string? SectionPath,
    string Snippet,
    string Text);

/// <summary>
/// <see cref="Found"/> is false when the documents contain no matching passage or the model
/// said so; <see cref="Sources"/> is then empty. <see cref="Notice"/> repeats the search
/// fallback notice (keyword-only) when there is one.
/// </summary>
public sealed record AnswerResponseDto(
    string Answer,
    bool Found,
    string? Notice,
    string SearchMode,
    string Model,
    long TookMs,
    IReadOnlyList<AnswerSourceDto> Sources,
    bool ProcessedLocally,
    // Phase 12: "high", "medium", "low" or "none" (ADR-0016).
    string Confidence,
    // Phase 12: "not medical or tax advice" / "not legal advice" note for Medical, Tax, Contract, Lease sources.
    string? Advice);

/// <summary>Server-sent events of <c>POST /api/ask/stream</c>: <c>delta</c>, then <c>done</c>, or <c>error</c>.</summary>
public abstract record AnswerStreamEvent
{
    public sealed record Delta(string Text) : AnswerStreamEvent;

    public sealed record Done(AnswerResponseDto Response) : AnswerStreamEvent;

    public sealed record Error(string Message) : AnswerStreamEvent;
}

namespace PrivateRag.Domain.Entities;

using System.Text.Json;

/// <summary>
/// Audit record of one answered question (Vault FR-8): which chunks were sent to which model, whether
/// that model was a cloud service, the search mode and the filters. Written by the answer services.
/// Deleting a document removes its id and its chunk ids here (FR-7).
/// </summary>
public sealed class QueryAudit
{
    public const int MaxQuestionLength = 4000;

    private readonly List<QueryAuditDocument> _documents = [];
    private string _chunkIdsJson = "[]";

    private QueryAudit()
    {
    }

    public QueryAudit(
        Guid id,
        DateTimeOffset timestampUtc,
        Guid? conversationId,
        string question,
        string filtersJson,
        IEnumerable<Guid> chunkIds,
        IEnumerable<Guid> documentIds,
        string modelUsed,
        bool wasCloudCall,
        string searchMode,
        bool found)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(filtersJson);
        ArgumentNullException.ThrowIfNull(chunkIds);
        ArgumentNullException.ThrowIfNull(documentIds);
        ArgumentNullException.ThrowIfNull(modelUsed);
        ArgumentNullException.ThrowIfNull(searchMode);

        Id = id;
        TimestampUtc = timestampUtc;
        ConversationId = conversationId;
        Question = question.Length > MaxQuestionLength ? question[..MaxQuestionLength] : question;
        FiltersJson = filtersJson;
        _chunkIdsJson = JsonSerializer.Serialize(chunkIds.Distinct().ToList());
        ModelUsed = modelUsed;
        WasCloudCall = wasCloudCall;
        SearchMode = searchMode;
        Found = found;

        foreach (var documentId in documentIds.Distinct())
        {
            _documents.Add(new QueryAuditDocument(id, documentId));
        }
    }

    public Guid Id { get; private set; }

    public DateTimeOffset TimestampUtc { get; private set; }

    public Guid? ConversationId { get; private set; }

    public string Question { get; private set; } = string.Empty;

    /// <summary>The search filters sent with the question, JSON object (jsonb column).</summary>
    public string FiltersJson { get; private set; } = "{}";

    /// <summary>Chunk ids sent to the model as context, JSON array (jsonb column).</summary>
    public string RetrievedChunkIdsJson
    {
        get => _chunkIdsJson;
        private set => _chunkIdsJson = value;
    }

    public string ModelUsed { get; private set; } = string.Empty;

    public bool WasCloudCall { get; private set; }

    public string SearchMode { get; private set; } = string.Empty;

    public bool Found { get; private set; }

    public IReadOnlyList<QueryAuditDocument> Documents => _documents;

    public IReadOnlyList<Guid> RetrievedChunkIds => JsonSerializer.Deserialize<List<Guid>>(_chunkIdsJson) ?? [];

    /// <summary>
    /// Forgets a deleted document: removes its chunk ids and its link. Returns true when the record
    /// no longer references any document (the caller then deletes it).
    /// </summary>
    public bool RemoveDocument(Guid documentId, IReadOnlyCollection<Guid> documentChunkIds)
    {
        _documents.RemoveAll(d => d.DocumentId == documentId);

        var remaining = RetrievedChunkIds.Where(chunkId => !documentChunkIds.Contains(chunkId)).ToList();
        _chunkIdsJson = JsonSerializer.Serialize(remaining);

        return _documents.Count == 0;
    }
}

public sealed class QueryAuditDocument
{
    private QueryAuditDocument()
    {
    }

    internal QueryAuditDocument(Guid queryAuditId, Guid documentId)
    {
        QueryAuditId = queryAuditId;
        DocumentId = documentId;
    }

    public Guid QueryAuditId { get; private set; }

    public Guid DocumentId { get; private set; }

    public QueryAudit QueryAudit { get; private set; } = null!;
}

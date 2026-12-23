namespace PrivateRag.Application.Privacy;

using PrivateRag.Application.Chat;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Enums;

/// <summary>
/// Where document text may go (Vault section 8, ADR-0015). Loopback endpoints (localhost, 127.0.0.0/8,
/// ::1) are local. In <see cref="PrivacyMode.AllowCloud"/> a document is sent to a cloud provider only
/// when it was uploaded with cloud consent and its type is not <c>Restricted</c> (Medical, Tax).
/// </summary>
public static class PrivacyPolicy
{
    /// <summary>True for http(s) endpoints whose host is a loopback address.</summary>
    public static bool IsLocalEndpoint(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && uri.IsLoopback;

    /// <summary>Restricted document types stay on local models even in <see cref="PrivacyMode.AllowCloud"/>.</summary>
    public static bool IsRestricted(DocumentType docType) => docType is DocumentType.Medical or DocumentType.Tax;

    /// <summary>Whether this document's text may be sent to a cloud provider.</summary>
    public static bool MaySendToCloud(PrivacyMode mode, DocumentType docType, bool documentAllowsCloud) =>
        mode == PrivacyMode.AllowCloud && documentAllowsCloud && !IsRestricted(docType);

    /// <summary>
    /// The error that stops startup when the privacy mode and the model configuration disagree;
    /// null when they are consistent.
    /// </summary>
    public static string? StartupProblem(PrivacyMode mode, EmbeddingOptions embedding, ChatOptions chat)
    {
        ArgumentNullException.ThrowIfNull(embedding);
        ArgumentNullException.ThrowIfNull(chat);

        if (mode != PrivacyMode.LocalOnly)
        {
            return null;
        }

        if (embedding.Enabled && embedding.IsGemini)
        {
            return "Privacy:Mode is LocalOnly but Embedding:Provider is 'gemini', a cloud service. "
                + "Use 'ollama', or set Privacy:Mode to AllowCloud to accept that document text is sent to Google.";
        }

        if (embedding.Enabled && !IsLocalEndpoint(embedding.ResolveEndpoint()))
        {
            return $"Privacy:Mode is LocalOnly but Embedding:Endpoint '{embedding.ResolveEndpoint()}' is not on this machine. "
                + "Use a local Ollama endpoint, or set Privacy:Mode to AllowCloud.";
        }

        if (!IsLocalEndpoint(chat.ResolveEndpoint()))
        {
            return $"Privacy:Mode is LocalOnly but Chat:Endpoint '{chat.ResolveEndpoint()}' is not on this machine. "
                + "Use a local Ollama endpoint, or set Privacy:Mode to AllowCloud.";
        }

        return null;
    }

    /// <summary>Answers are produced locally when the chat endpoint is on this machine.</summary>
    public static bool AnswersAreLocal(ChatOptions chat) => IsLocalEndpoint(chat.ResolveEndpoint());
}

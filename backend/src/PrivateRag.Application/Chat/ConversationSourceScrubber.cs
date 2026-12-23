namespace PrivateRag.Application.Chat;

using System.Text.Json.Nodes;

/// <summary>
/// Complete deletion (Vault FR-7): removes the sources of a deleted document from a stored
/// conversation answer and renumbers the remaining citations, so no text of the deleted
/// document stays in the conversation. Answer markers <c>[n]</c> of removed sources are left as
/// text; the sources list shown with the answer no longer contains the document.
/// </summary>
public static class ConversationSourceScrubber
{
    /// <summary>Returns the new JSON, or null when the document does not appear.</summary>
    public static string? RemoveDocument(string sourcesJson, Guid documentId)
    {
        if (string.IsNullOrWhiteSpace(sourcesJson) || !sourcesJson.Contains(documentId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(sourcesJson);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (node is not JsonArray sources)
        {
            return null;
        }

        var removed = false;
        for (var i = sources.Count - 1; i >= 0; i--)
        {
            if (sources[i] is JsonObject source &&
                Guid.TryParse(source["documentId"]?.GetValue<string>(), out var id) &&
                id == documentId)
            {
                sources.RemoveAt(i);
                removed = true;
            }
        }

        if (!removed)
        {
            return null;
        }

        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i] is JsonObject source)
            {
                source["number"] = i + 1;
            }
        }

        return sources.ToJsonString();
    }
}

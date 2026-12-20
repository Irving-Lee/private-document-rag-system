namespace PrivateRag.Application.Documents;

/// <summary>
/// Expected, user-facing document errors. The API layer maps each kind to an
/// HTTP status code; anything else is treated as an unexpected server error.
/// </summary>
public enum DocumentErrorKind
{
    Validation,
    NotFound,
    Conflict
}

public class DocumentException : Exception
{
    public DocumentException(DocumentErrorKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public DocumentErrorKind Kind { get; }
}

public sealed class DocumentValidationException : DocumentException
{
    public DocumentValidationException(string message, Exception? innerException = null)
        : base(DocumentErrorKind.Validation, message, innerException)
    {
    }
}

public sealed class DocumentNotFoundException : DocumentException
{
    public DocumentNotFoundException(Guid documentId)
        : base(DocumentErrorKind.NotFound, $"Document '{documentId}' was not found.")
    {
        DocumentId = documentId;
    }

    public Guid DocumentId { get; }
}

public sealed class DocumentConflictException : DocumentException
{
    public DocumentConflictException(string message)
        : base(DocumentErrorKind.Conflict, message)
    {
    }
}

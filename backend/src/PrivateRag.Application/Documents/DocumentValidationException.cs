namespace PrivateRag.Application.Documents;

public sealed class DocumentValidationException : Exception
{
    public DocumentValidationException(string message) : base(message)
    {
    }
}

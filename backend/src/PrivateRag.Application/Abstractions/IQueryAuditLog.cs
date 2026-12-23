namespace PrivateRag.Application.Abstractions;

using PrivateRag.Domain.Entities;

/// <summary>
/// Stores the audit record of an answered question (Vault FR-8). Failures must never break the
/// answer, so the answer services catch and log them.
/// </summary>
public interface IQueryAuditLog
{
    Task WriteAsync(QueryAudit entry, CancellationToken cancellationToken = default);
}

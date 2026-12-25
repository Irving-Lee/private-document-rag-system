namespace PrivateRag.Api.Hosting;

/// <summary>
/// <c>Auth</c> section (Vault §8.1: "Authentication on the API even for single-user use (local token)").
/// The token never lives in source control; set it with
/// <c>dotnet user-secrets set "Auth:ApiToken" "&lt;token&gt;"</c> or the environment variable
/// <c>Auth__ApiToken</c>. When it is empty, authentication is off (the API still binds to localhost only).
/// </summary>
public sealed class ApiTokenOptions
{
    public const string SectionName = "Auth";

    /// <summary>A token shorter than this is refused at startup (a guessable token protects nothing).</summary>
    public const int MinimumLength = 16;

    public string? ApiToken { get; set; }

    /// <summary>The trimmed token, or null when authentication is off.</summary>
    public string? ResolveToken() => string.IsNullOrWhiteSpace(ApiToken) ? null : ApiToken.Trim();

    public void Validate()
    {
        if (ResolveToken() is { } token && token.Length < MinimumLength)
        {
            throw new InvalidOperationException(
                $"Auth:ApiToken must be at least {MinimumLength} characters. Generate one with 'openssl rand -base64 32' " +
                "(or docs/setup.md's PowerShell command) and set it with 'dotnet user-secrets set \"Auth:ApiToken\" \"<value>\"' " +
                "or the environment variable Auth__ApiToken. Leave it empty to run without a token (localhost only).");
        }
    }
}

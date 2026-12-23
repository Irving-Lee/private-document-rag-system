namespace PrivateRag.Application.Configuration;

/// <summary>Privacy modes (Vault section 8.1, ADR-0015).</summary>
public enum PrivacyMode
{
    /// <summary>Nothing leaves the machine: local models only (Ollama, Tesseract). The default.</summary>
    LocalOnly = 0,

    /// <summary>Cloud providers may be configured; each document still needs its own cloud consent.</summary>
    AllowCloud = 1,
}

/// <summary>
/// <c>Privacy</c> section. In <see cref="PrivacyMode.LocalOnly"/> the API refuses to start when a cloud
/// embedding provider or a non-loopback chat endpoint is configured.
/// </summary>
public sealed class PrivacyOptions
{
    public const string SectionName = "Privacy";

    public PrivacyMode Mode { get; set; } = PrivacyMode.LocalOnly;

    public bool IsLocalOnly => Mode == PrivacyMode.LocalOnly;

    public void Validate()
    {
        if (!Enum.IsDefined(Mode))
        {
            throw new InvalidOperationException(
                $"Privacy:Mode must be {PrivacyMode.LocalOnly} or {PrivacyMode.AllowCloud}, not {(int)Mode}.");
        }
    }
}

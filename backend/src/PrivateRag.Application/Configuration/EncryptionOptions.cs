namespace PrivateRag.Application.Configuration;

/// <summary>
/// <c>Encryption</c> section (ADR-0006, M4): original files are stored in an AES-256-GCM envelope.
/// The master key never lives in source control; set it with
/// <c>dotnet user-secrets set "Encryption:MasterKey" "&lt;base64&gt;"</c> or the environment variable
/// <c>Encryption__MasterKey</c>.
/// </summary>
public sealed class EncryptionOptions
{
    public const string SectionName = "Encryption";

    public const int KeySizeBytes = 32;

    public bool Enabled { get; set; } = true;

    /// <summary>Base64 of 32 random bytes (current key).</summary>
    public string? MasterKey { get; set; }

    /// <summary>Base64 of the previous key, needed only until <c>/api/admin/encryption/rotate</c> has re-encrypted every file.</summary>
    public string? PreviousMasterKey { get; set; }

    /// <summary>Decodes a key or returns null when it is empty; throws when it is not a base64 32-byte value.</summary>
    public static byte[]? DecodeKey(string? value, string settingName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(value.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{settingName} must be base64 (32 random bytes, see docs/setup.md).");
        }

        if (bytes.Length != KeySizeBytes)
        {
            throw new InvalidOperationException($"{settingName} must decode to exactly {KeySizeBytes} bytes, not {bytes.Length}.");
        }

        return bytes;
    }

    /// <summary>Fails at startup when encryption is enabled and no usable key is configured.</summary>
    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        if (DecodeKey(MasterKey, $"{SectionName}:MasterKey") is null)
        {
            throw new InvalidOperationException(
                "Encryption:MasterKey is missing. Generate one with " +
                "'openssl rand -base64 32' (or docs/setup.md's PowerShell command), store it with " +
                "'dotnet user-secrets set \"Encryption:MasterKey\" \"<value>\"' in PrivateRag.Api or the " +
                "environment variable Encryption__MasterKey, and keep a copy somewhere safe: files cannot be " +
                "decrypted without it. Set Encryption:Enabled=false to store files unencrypted.");
        }

        DecodeKey(PreviousMasterKey, $"{SectionName}:PreviousMasterKey");
    }
}

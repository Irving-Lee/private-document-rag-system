namespace PrivateRag.Infrastructure.Encryption;

using System.Security.Cryptography;
using PrivateRag.Application.Configuration;

/// <summary>
/// In-file envelope (ADR-0006): <c>magic "PRAE1" (5) | key id (4) | nonce (12) | AES-256-GCM ciphertext | tag (16)</c>.
/// The key id is the first 4 bytes of SHA-256(key), so rotation can tell which key a file needs
/// without trying keys. The magic and key id are authenticated as associated data.
/// Files without the magic are legacy plaintext and are still readable.
/// </summary>
public static class FileEnvelope
{
    public static ReadOnlySpan<byte> Magic => "PRAE1"u8;

    public const int HeaderLength = 5 + 4;
    public const int NonceLength = 12;
    public const int TagLength = 16;
    public const int CiphertextOffset = HeaderLength + NonceLength;

    public const int Overhead = CiphertextOffset + TagLength;

    public static bool IsEnvelope(ReadOnlySpan<byte> data) => data.Length >= HeaderLength && data[..5].SequenceEqual(Magic);

    public static bool LooksTruncated(ReadOnlySpan<byte> data) =>
        data.Length is >= 5 and < HeaderLength && data[..5].SequenceEqual(Magic);

    public static int KeyId(byte[] key) => BitConverter.ToInt32(SHA256.HashData(key), 0);

    public static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagLength];
        var header = new byte[HeaderLength];
        Magic.CopyTo(header);
        BitConverter.TryWriteBytes(header.AsSpan(5, 4), KeyId(key));

        using (var aes = new AesGcm(key, TagLength))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag, header);
        }

        var result = new byte[Overhead + plaintext.Length];
        header.CopyTo(result, 0);
        nonce.CopyTo(result, HeaderLength);
        ciphertext.CopyTo(result, CiphertextOffset);
        tag.CopyTo(result, result.Length - TagLength);
        return result;
    }

    /// <summary>Decrypts an envelope; <paramref name="keyResolver"/> maps the file's key id to a key (null when unknown).</summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> data, Func<int, byte[]?> keyResolver)
    {
        if (LooksTruncated(data))
        {
            throw new CryptographicException("The encrypted file is truncated.");
        }

        if (!IsEnvelope(data) || data.Length < Overhead)
        {
            throw new CryptographicException("The file is not a Vault encrypted file.");
        }

        var keyId = BitConverter.ToInt32(data.Slice(5, 4));
        var key = keyResolver(keyId)
            ?? throw new CryptographicException(
                "The file was encrypted with a key that is not configured. Set Encryption:PreviousMasterKey to the old key.");

        var plaintext = new byte[data.Length - Overhead];

        try
        {
            var nonce = data.Slice(HeaderLength, NonceLength).ToArray();
            var ciphertext = data.Slice(CiphertextOffset, plaintext.Length).ToArray();
            var tag = data.Slice(data.Length - TagLength, TagLength).ToArray();
            var header = data[..HeaderLength].ToArray();

            using (var aes = new AesGcm(key, TagLength))
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext, header);
            }
        }
        catch (AuthenticationTagMismatchException exception)
        {
            throw new CryptographicException("The encrypted file was modified or the key is wrong.", exception);
        }

        return plaintext;
    }
}

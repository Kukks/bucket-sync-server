using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BucketSync.Cse;

/// <summary>
/// cse-v1 client-side encryption envelope (reference implementation).
/// Data is sealed under a random per-record DEK (AES-256-GCM); the DEK is wrapped
/// (also AES-256-GCM) to one or more recipients. Phase 1 wraps to the owner key only.
/// The whole envelope is JSON, UTF-8 encoded — opaque to the server, which reads only the Scheme tag.
///
/// The data encryption is bound to the bucket key it is stored under, via the GCM AAD.
/// Without that, the tag would prove only that the bytes were produced by a KWK holder
/// and had not been altered — not WHERE they belonged — so a malicious server could
/// serve the ciphertext of one key in response to a read of another and the client
/// would accept it. Binding the key makes a relocated envelope fail its tag.
/// </summary>
public static class CseV1Envelope
{
    public const string Scheme = "cse-v1";

    /// <summary>
    /// Associated data bound into the data-encryption tag: the scheme, domain-separated,
    /// followed by the bucket key the envelope is stored under. The fixed prefix makes the
    /// encoding unambiguous whatever the key contains.
    /// </summary>
    public static byte[] Aad(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Encoding.UTF8.GetBytes($"bucket-sync:{Scheme}:{key}");
    }

    /// <param name="key">
    /// The bucket key this value will be stored under (e.g. <c>"swap:abc"</c>). Bound into the
    /// data tag, so <see cref="Open"/> must be given the same key or it throws.
    /// </param>
    public static byte[] Seal(byte[] plaintext, byte[] keyWrappingKey, string key)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(key);
        if (keyWrappingKey is not { Length: 32 })
            throw new ArgumentException("key-wrapping key must be 32 bytes", nameof(keyWrappingKey));

        var dek = RandomNumberGenerator.GetBytes(32);
        try
        {
            var iv = RandomNumberGenerator.GetBytes(12);
            var ct = new byte[plaintext.Length];
            var dataTag = new byte[16];
            using (var gcm = new AesGcm(dek, 16))
                gcm.Encrypt(iv, plaintext, ct, dataTag, Aad(key));

            // The DEK wrap is deliberately NOT bound to the key: the DEK is random per
            // record and worthless without the data tag, which is bound — so a relocated
            // envelope already fails. One binding is one thing for every SDK to match.
            var wrapNonce = RandomNumberGenerator.GetBytes(12);
            var wrappedDek = new byte[dek.Length];
            var wrapTag = new byte[16];
            using (var gcm = new AesGcm(keyWrappingKey, 16))
                gcm.Encrypt(wrapNonce, dek, wrappedDek, wrapTag);

            var envelope = new Envelope(
                V: Scheme, Alg: "AES-256-GCM",
                Recipients: new List<Recipient> { new("owner", wrappedDek, wrapNonce, wrapTag) },
                Iv: iv, Ct: ct, Tag: dataTag);

            return JsonSerializer.SerializeToUtf8Bytes(envelope, CseJsonContext.Default.Envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    /// <param name="key">
    /// The bucket key the envelope was stored under. Must match the one passed to
    /// <see cref="Seal"/>; a mismatch fails the GCM tag, which is the point.
    /// </param>
    public static byte[] Open(byte[] envelopeBytes, byte[] keyWrappingKey, string key)
    {
        ArgumentNullException.ThrowIfNull(envelopeBytes);
        ArgumentNullException.ThrowIfNull(key);
        // Same 32-byte contract as Seal. AesGcm also accepts 16- and 24-byte keys, so
        // without this Open would decrypt envelopes wrapped under AES-128/192 — a
        // weaker format than this scheme allows, which Seal will not even produce.
        if (keyWrappingKey is not { Length: 32 })
            throw new ArgumentException("key-wrapping key must be 32 bytes", nameof(keyWrappingKey));

        var envelope = JsonSerializer.Deserialize(envelopeBytes, CseJsonContext.Default.Envelope)
                       ?? throw new CryptographicException("malformed cse-v1 envelope");
        if (envelope.V != Scheme)
            throw new CryptographicException($"unexpected scheme: {envelope.V}");

        var recipient = envelope.Recipients.FirstOrDefault(r => r.Type == "owner")
                        ?? throw new CryptographicException("no owner recipient");

        var dek = new byte[32]; // DEK is always 32 bytes; AesGcm rejects a wrong-size key if the envelope is malformed
        try
        {
            using (var gcm = new AesGcm(keyWrappingKey, 16))
                gcm.Decrypt(recipient.Nonce, recipient.WrappedDek, recipient.Tag, dek); // throws on wrong key

            var plaintext = new byte[envelope.Ct.Length];
            using (var gcm = new AesGcm(dek, 16))
                gcm.Decrypt(envelope.Iv, envelope.Ct, envelope.Tag, plaintext, Aad(key)); // throws on a wrong key name
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }
}

internal sealed record Recipient(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("wrappedDek")] byte[] WrappedDek,
    [property: JsonPropertyName("nonce")] byte[] Nonce,
    [property: JsonPropertyName("tag")] byte[] Tag);

internal sealed record Envelope(
    [property: JsonPropertyName("v")] string V,
    [property: JsonPropertyName("alg")] string Alg,
    [property: JsonPropertyName("recipients")] List<Recipient> Recipients,
    [property: JsonPropertyName("iv")] byte[] Iv,
    [property: JsonPropertyName("ct")] byte[] Ct,
    [property: JsonPropertyName("tag")] byte[] Tag);

/// <summary>
/// Source-generated JSON metadata for the envelope, so this library stays usable from a
/// trimmed or NativeAOT client. Reflection-based serialization is the usual way a
/// reference library like this one breaks in exactly the consumers it targets — C#
/// wallets, which are the population most likely to trim.
///
/// The generated writer must produce byte-identical output to the documented wire format;
/// the interop vector test is what proves it still does.
/// </summary>
[JsonSerializable(typeof(Envelope))]
internal sealed partial class CseJsonContext : JsonSerializerContext;

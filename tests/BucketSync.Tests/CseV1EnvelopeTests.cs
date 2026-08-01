using System.Security.Cryptography;
using System.Text;
using BucketSync.Cse;

namespace BucketSync.Tests;

public class CseV1EnvelopeTests
{
    private const string Key = "swap:abc";

    private static byte[] Kwk() => RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void Seal_then_Open_round_trips()
    {
        var kwk = Kwk();
        var plaintext = Encoding.UTF8.GetBytes("""{"vtxo":"abc","amount":1000}""");
        var envelope = CseV1Envelope.Seal(plaintext, kwk, Key);

        Assert.NotEqual(plaintext, envelope);
        Assert.Equal(plaintext, CseV1Envelope.Open(envelope, kwk, Key));
    }

    [Fact]
    public void Open_with_wrong_key_throws()
    {
        var envelope = CseV1Envelope.Seal(Encoding.UTF8.GetBytes("secret"), Kwk(), Key);
        Assert.ThrowsAny<CryptographicException>(() => CseV1Envelope.Open(envelope, Kwk(), Key));
    }

    /// <summary>
    /// The point of the AAD binding. A malicious server can serve the ciphertext stored at
    /// one bucket key in response to a read of another; an unbound tag proves only that the
    /// bytes were unaltered, not where they belonged, so the client would accept it.
    /// </summary>
    [Fact]
    public void Open_under_a_different_bucket_key_throws()
    {
        var kwk = Kwk();
        var envelope = CseV1Envelope.Seal(Encoding.UTF8.GetBytes("owned by swap:abc"), kwk, "swap:abc");

        Assert.ThrowsAny<CryptographicException>(
            () => CseV1Envelope.Open(envelope, kwk, "swap:victim"));
    }

    [Fact]
    public void Tampered_ciphertext_throws()
    {
        var kwk = Kwk();
        var envelope = CseV1Envelope.Seal(Encoding.UTF8.GetBytes("secret payload"), kwk, Key);

        // Corrupt a byte INSIDE the ciphertext ("ct") field — valid JSON, valid base64 —
        // so GCM tag verification (not JSON parsing) is what must reject it.
        var node = System.Text.Json.Nodes.JsonNode.Parse(envelope)!;
        var ct = Convert.FromBase64String(node["ct"]!.GetValue<string>());
        ct[0] ^= 0xFF;
        node["ct"] = Convert.ToBase64String(ct);
        var tampered = Encoding.UTF8.GetBytes(node.ToJsonString());

        Assert.ThrowsAny<CryptographicException>(() => CseV1Envelope.Open(tampered, kwk, Key));
    }

    /// <summary>
    /// AesGcm accepts 16- and 24-byte keys, so without an explicit guard Open would
    /// decrypt envelopes wrapped under AES-128/192 — weaker than this scheme permits,
    /// and something Seal refuses to produce. Both ends must enforce the same contract.
    /// </summary>
    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void Rejects_a_key_wrapping_key_that_is_not_32_bytes(int length)
    {
        var shortKey = RandomNumberGenerator.GetBytes(length);
        var envelope = CseV1Envelope.Seal(Encoding.UTF8.GetBytes("x"), Kwk(), Key);

        Assert.Throws<ArgumentException>(
            () => CseV1Envelope.Seal(Encoding.UTF8.GetBytes("x"), shortKey, Key));
        Assert.Throws<ArgumentException>(() => CseV1Envelope.Open(envelope, shortKey, Key));
    }

    [Fact]
    public void Envelope_advertises_scheme()
    {
        var json = Encoding.UTF8.GetString(CseV1Envelope.Seal(Encoding.UTF8.GetBytes("x"), Kwk(), Key));
        Assert.Contains("cse-v1", json);
    }

    [Fact]
    public void Aad_is_domain_separated_and_key_bound()
    {
        Assert.Equal("bucket-sync:cse-v1:swap:abc", Encoding.UTF8.GetString(CseV1Envelope.Aad("swap:abc")));
        Assert.NotEqual(CseV1Envelope.Aad("a"), CseV1Envelope.Aad("b"));
    }

    /// <summary>
    /// The interop vector published in docs/cse-v1.md. Any non-C# SDK must open this to the
    /// same plaintext; if this test and the TypeScript one ever disagree, the implementations
    /// have diverged and the spec is the arbiter.
    /// </summary>
    [Fact]
    public void Opens_the_published_interop_vector()
    {
        var kwk = Convert.FromHexString(CseV1Vector.KwkHex);
        var envelope = Convert.FromBase64String(CseV1Vector.EnvelopeBase64);

        var plaintext = CseV1Envelope.Open(envelope, kwk, CseV1Vector.Key);

        Assert.Equal(CseV1Vector.Plaintext, Encoding.UTF8.GetString(plaintext));
        // Same bytes, wrong key name — the binding must reject it.
        Assert.ThrowsAny<CryptographicException>(
            () => CseV1Envelope.Open(envelope, kwk, "contract:other"));
    }
}

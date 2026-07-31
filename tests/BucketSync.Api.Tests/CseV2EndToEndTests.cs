using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using BucketSync.Cse;

namespace BucketSync.Api.Tests;

public class CseV2EndToEndTests
{
    [Fact]
    public async Task Real_cse_v2_ciphertext_round_trips_through_the_opaque_store()
    {
        await using var factory = new WebApplicationFactory<Program>(); // in-memory backend (default)
        var client = factory.CreateClient();

        var token = await TestAuth.AuthenticateAsync(client, RandomNumberGenerator.GetBytes(32));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Client seals a real envelope; the server only ever sees these opaque bytes.
        var kwk = RandomNumberGenerator.GetBytes(32); // key-wrapping key, distinct from the signing key
        var plaintext = System.Text.Encoding.UTF8.GetBytes("""{"vtxo":"abc","state":"settled"}""");
        const string key = "vtxo:abc";
        var envelope = CseV2Envelope.Seal(plaintext, kwk, key);

        var commit = await client.PostAsJsonAsync("/v1/bucket/commit",
            new CommitRequest(new[] { new WriteOpDto(key, 0, CseV2Envelope.Scheme, Convert.ToBase64String(envelope), false) }));
        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);

        // Read it back and decrypt — proves opaque storage round-trips end to end.
        var entries = (await (await client.PostAsJsonAsync("/v1/bucket/get", new GetRequest(new[] { key })))
            .Content.ReadFromJsonAsync<EntriesResponse>())!;
        var entry = Assert.Single(entries.Entries);
        Assert.Equal("cse-v2", entry.Scheme);

        var storedEnvelope = Convert.FromBase64String(entry.Value);
        Assert.Equal(plaintext, CseV2Envelope.Open(storedEnvelope, kwk, key));

        // The envelope is bound to its bucket key: the same stored bytes served under a
        // different key must not open, which is what stops a malicious server relocating
        // a record between keys.
        Assert.ThrowsAny<CryptographicException>(
            () => CseV2Envelope.Open(storedEnvelope, kwk, "vtxo:other"));
    }
}

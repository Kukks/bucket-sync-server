using System.Text.Json;

namespace BucketSync.Api.Tests;

/// <summary>
/// Guards docs/openapi.json, the committed spec generated at build time (see the OpenApi targets in
/// BucketSync.Api.csproj). Results.Ok/Results.Json return an untyped IResult, so an endpoint added
/// without an explicit .Produces lands in the document as a bare "200 OK" with no schema — which is
/// how the document once described EVERY endpoint, leaving non-.NET SDK authors with no documented
/// response body at all, the 409 CAS-conflict body included.
///
/// These assert the generated document rather than endpoint metadata on purpose: metadata can be
/// present and still never reach the document (a group-level ProducesResponseTypeMetadata compiles
/// and applies, yet emits nothing), so metadata is not a faithful proxy for what clients read.
/// </summary>
public class OpenApiDocumentTests
{
    // Endpoints that answer with a JSON body on success. Each must document a 200 with a schema.
    private static readonly (string Path, string Verb)[] JsonBodyEndpoints =
    [
        ("/health", "get"),
        ("/v1/auth/schnorr/challenge", "post"),
        ("/v1/auth/schnorr/register", "post"),
        ("/v1/auth/schnorr/verify", "post"),
        ("/v1/auth/passkey/challenge", "post"),
        ("/v1/auth/passkey/register", "post"),
        ("/v1/auth/passkey/verify", "post"),
        ("/v1/bucket/head", "get"),
        ("/v1/bucket/get", "post"),
        ("/v1/bucket/commit", "post"),
        ("/v1/bucket/diff", "get"),
        ("/v1/bucket/changes", "get"),
    ];

    // Everything behind the bearer filter, which can short-circuit any of them with a 401.
    private static readonly (string Path, string Verb)[] BearerEndpoints =
    [
        ("/v1/auth/session", "delete"),
        ("/v1/bucket/head", "get"),
        ("/v1/bucket/get", "post"),
        ("/v1/bucket/commit", "post"),
        ("/v1/bucket/diff", "get"),
        ("/v1/bucket/changes", "get"),
        ("/v1/bucket/stream", "get"),
    ];

    private static JsonElement Operation(JsonElement doc, string path, string verb) =>
        doc.GetProperty("paths").GetProperty(path).GetProperty(verb);

    private static JsonElement LoadDocument()
    {
        // Walk up from the test bin directory to the repo root (the solution file marks it).
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BucketSync.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var spec = Path.Combine(dir!.FullName, "docs", "openapi.json");
        Assert.True(File.Exists(spec), $"generated spec missing at {spec}");
        return JsonDocument.Parse(File.ReadAllText(spec)).RootElement;
    }

    [Fact]
    public void Every_json_endpoint_documents_a_200_response_schema()
    {
        var doc = LoadDocument();

        foreach (var (path, verb) in JsonBodyEndpoints)
        {
            var ok = Operation(doc, path, verb).GetProperty("responses").GetProperty("200");
            Assert.True(ok.TryGetProperty("content", out var content), $"{verb.ToUpperInvariant()} {path}: 200 has no body");
            var schema = content.GetProperty("application/json").GetProperty("schema");
            Assert.True(schema.TryGetProperty("$ref", out var reference), $"{verb.ToUpperInvariant()} {path}: 200 body has no schema ref");

            // The reference must actually resolve, or clients codegen against a dangling $ref.
            var name = reference.GetString()!.Split('/')[^1];
            Assert.True(doc.GetProperty("components").GetProperty("schemas").TryGetProperty(name, out _),
                $"{verb.ToUpperInvariant()} {path}: 200 references unknown schema {name}");
        }
    }

    [Fact]
    public void Bearer_protected_endpoints_document_401()
    {
        var doc = LoadDocument();

        foreach (var (path, verb) in BearerEndpoints)
        {
            var responses = Operation(doc, path, verb).GetProperty("responses");
            Assert.True(responses.TryGetProperty("401", out _), $"{verb.ToUpperInvariant()} {path}: 401 undocumented");
        }
    }

    /// <summary>
    /// The specific regression that broke the TypeScript client: the CAS-conflict response carries a
    /// CommitResponse body, but the document described 409 not at all.
    /// </summary>
    [Fact]
    public void Commit_documents_the_409_conflict_body()
    {
        var responses = Operation(LoadDocument(), "/v1/bucket/commit", "post").GetProperty("responses");

        foreach (var status in new[] { "200", "409" })
        {
            Assert.True(responses.TryGetProperty(status, out var response), $"commit: {status} undocumented");
            var reference = response.GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString();
            Assert.EndsWith("/CommitResponse", reference);
        }
    }

    [Fact]
    public void Stream_documents_itself_as_an_event_stream()
    {
        var ok = Operation(LoadDocument(), "/v1/bucket/stream", "get").GetProperty("responses").GetProperty("200");
        Assert.True(ok.GetProperty("content").TryGetProperty("text/event-stream", out _),
            "stream: 200 does not advertise text/event-stream");
    }
}

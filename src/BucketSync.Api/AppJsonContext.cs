using System.Text.Json.Serialization;

namespace BucketSync.Api;

/// <summary>Health endpoint payload (named so it is source-gen serializable, not anonymous).</summary>
public record HealthResponse(string Status);

/// <summary>
/// Source-generated JSON metadata for every type that crosses the wire. Registered via
/// ConfigureHttpJsonOptions so minimal-API (de)serialization uses no reflection — required for
/// NativeAOT / trimming. Add any new request/response DTO here.
///
/// CamelCase is set on the context itself (not just the runtime options) so that responses
/// written with an explicit JsonTypeInfo — e.g. the 409 conflict path's
/// <c>Results.Json(body, AppJsonContext.Default.CommitResponse, ...)</c> — use the SAME casing as
/// options-driven responses (<c>Results.Ok</c>). Without this the 409 body came out PascalCase
/// while 200 was camelCase, which case-insensitive .NET clients tolerate but case-sensitive
/// (e.g. JavaScript) clients do not.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(ChallengeResponse))]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(SchnorrAuthRequest))]
[JsonSerializable(typeof(PasskeyChallengeResponse))]
[JsonSerializable(typeof(PasskeyRegisterRequest))]
[JsonSerializable(typeof(PasskeyVerifyRequest))]
[JsonSerializable(typeof(HeadResponse))]
[JsonSerializable(typeof(GetRequest))]
[JsonSerializable(typeof(EntryDto))]
[JsonSerializable(typeof(EntriesResponse))]
[JsonSerializable(typeof(WriteOpDto))]
[JsonSerializable(typeof(CommitRequest))]
[JsonSerializable(typeof(ConflictDto))]
[JsonSerializable(typeof(CommitResponse))]
[JsonSerializable(typeof(DiffResponse))]
[JsonSerializable(typeof(ChangesResponse))]
internal sealed partial class AppJsonContext : JsonSerializerContext;

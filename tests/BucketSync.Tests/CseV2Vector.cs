namespace BucketSync.Tests;

/// <summary>
/// The `cse-v2` interop vector published in docs/cse-v2.md.
///
/// It was produced by the TypeScript implementation (`@arkade-os/sync`), not this one, so a
/// passing test here proves the two agree on the wire format and — critically — on the exact
/// AAD bytes. Nothing else would catch a silent divergence: both sides can be internally
/// consistent and still be mutually unreadable.
///
/// Keep in lockstep with docs/cse-v2.md and the TypeScript test of the same name.
/// </summary>
public static class CseV2Vector
{
    public const string KwkHex = "4b2f8a1c6d3e5f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8";
    public const string Key = "swap:interop";
    public const string Plaintext = """{"id":"swap-interop","preimage":"deadbeef"}""";

    public const string EnvelopeBase64 =
        "eyJ2IjoiY3NlLXYyIiwiYWxnIjoiQUVTLTI1Ni1HQ00iLCJyZWNpcGllbnRzIjpbeyJ0eXBlIjoib3duZXIiLCJ3cmFwcGVk" +
        "RGVrIjoiZEZyQVB4a05XTm9PVlZKdGRvYnR2ZDQxK0FLc3NVQmVPaDF0UTF6SWp1dz0iLCJub25jZSI6IkdmSjZURnovWnJp" +
        "UkpSRVciLCJ0YWciOiIvSW82STVCWis5eXp1WkpncUdPV3N3PT0ifV0sIml2IjoiMGNqa0s3VTVyVXBKY0VzeSIsImN0Ijoi" +
        "QUJMNTUvM1RGbWs4Z254bk5EeXZMZUE1a2UzZERZUkEzVW5HM1FiOVRBZ2tydzhKWTQ5SVBnR3JWdz09IiwidGFnIjoiNlZN" +
        "Wm1GaFFNTUdpQ3orNnNhZUN3QT09In0=";
}

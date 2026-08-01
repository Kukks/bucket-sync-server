namespace BucketSync.Tests;

/// <summary>
/// The `cse-v1` interop vector published in docs/cse-v1.md.
///
/// It was produced by the TypeScript implementation (`@arkade-os/sync`), not this one, so a
/// passing test here proves the two agree on the wire format and — critically — on the exact
/// AAD bytes. Nothing else would catch a silent divergence: both sides can be internally
/// consistent and still be mutually unreadable.
///
/// Keep in lockstep with docs/cse-v1.md and the TypeScript test of the same name.
/// </summary>
public static class CseV1Vector
{
    public const string KwkHex = "4b2f8a1c6d3e5f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8";
    public const string Key = "swap:interop";
    public const string Plaintext = """{"id":"swap-interop","preimage":"deadbeef"}""";

    public const string EnvelopeBase64 =
        "eyJ2IjoiY3NlLXYxIiwiYWxnIjoiQUVTLTI1Ni1HQ00iLCJyZWNpcGllbnRzIjpbeyJ0eXBlIjoib3duZXIiLCJ3cmFwcGVk" +
        "RGVrIjoiZTNIa3lzcU5XMFNOd1BSQWpZY1Qzd044S29LQk5UR3gyZ2pOSGVjT0I0dz0iLCJub25jZSI6IndmK2xBRWc0Z1l2" +
        "bFF0Z3YiLCJ0YWciOiI4WkJneVJxTTNHSDlNeGNodmRkNnJBPT0ifV0sIml2IjoiOG55NElBN2JGQlduRjNSYiIsImN0Ijoi" +
        "eUl0TjBkeThzVVh4MXk1ZTJVTGhqL0tSRFpUcGx0cXhPK1NDek5zWlJyMHFiNkFRR1dxMzN1Y0lhQT09IiwidGFnIjoidEJZ" +
        "Mk0xZ21pNGxTZTJVK3dEZUdMdz09In0=";
}

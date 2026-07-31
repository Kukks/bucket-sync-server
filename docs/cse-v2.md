# `cse-v2` envelope format

Client-side encryption for bucket values. The server stores the envelope **opaquely** and never
decrypts it — it only reads the entry's `scheme` tag (`"cse-v2"`). This doc is the wire format so
non-C# clients can interoperate. Reference implementation: `src/BucketSync.Cse/CseV2Envelope.cs`.

## What changed from `cse-v1`

`cse-v1` used no AAD, so its GCM tag proved only that the bytes came from a KWK holder and had not
been altered — **not where they belonged**. A malicious or compromised server could therefore serve
the ciphertext stored at one bucket key in answer to a read of another, and the client would accept
it. Since an untrusted server is the whole premise of this design, that was a real gap.

`cse-v2` binds the data encryption to the bucket key via the GCM AAD. A relocated envelope now fails
its tag. The JSON shape is unchanged — AAD is never stored — but **v1 and v2 ciphertexts are not
interchangeable**, which is why the scheme tag moves. A v1 envelope must be rejected by its `v` field
rather than failing later with a confusing tag error.

Still **not** addressed: rollback. Versions are plaintext and server-assigned, so a server can serve
an older ciphertext for the correct key. Binding a version would require knowing it at seal time,
which CAS decides at commit time. Treat freshness as unauthenticated.

## TL;DR

- A random **per-record DEK** (32-byte AES-256 key) encrypts the value with **AES-256-GCM**.
- The DEK is **wrapped** (also AES-256-GCM) to one or more **recipients**. Phase 1 = one `owner`
  recipient, wrapped under the client's 32-byte **key-wrapping key (KWK)**.
- The **KWK is NOT the BIP-340 signing key** — derive a separate key from the seed (spec §7).
- The envelope is a JSON object, UTF-8 encoded. That UTF-8 byte string is the value the client
  base64-encodes into a commit op's `value` field. (So the API `value` is `base64(envelope-JSON-bytes)`.)
- GCM auth tags are **16 bytes**; all nonces/IVs are **12 bytes**.
- The **data encryption uses AAD**; the DEK wrap does not (see [AAD](#aad)).
- All `byte[]` fields below are **standard base64 strings** (RFC 4648, with `=` padding — not base64url).

## AAD

```
AAD = UTF-8("bucket-sync:cse-v2:" + key)
```

where `key` is the bucket key the value is stored under, verbatim (e.g. `swap:abc`). The fixed prefix
keeps the encoding unambiguous whatever the key contains, and domain-separates it from the other
labels in this protocol (`bucket-sync:auth:v1`, `bucket-sync:cse-v1:kwk`).

Applied to the **data** encryption only. The DEK wrap is deliberately left unbound: the DEK is random
per record and worthless without the data tag, which is bound — so a relocated envelope already fails.
One binding is one thing for every SDK to implement identically.

> The KWK's HKDF label remains `bucket-sync:cse-v1:kwk`. It names a *key-derivation domain*, not the
> envelope format; the KWK is the same key material under v2, and changing the label would rotate
> every wallet's encryption key for no security gain.

## JSON shape

```json
{
  "v": "cse-v2",
  "alg": "AES-256-GCM",
  "recipients": [
    { "type": "owner", "wrappedDek": "<b64>", "nonce": "<b64>", "tag": "<b64>" }
  ],
  "iv": "<b64>",
  "ct": "<b64>",
  "tag": "<b64>"
}
```

| Field | Type | Bytes | Meaning |
|---|---|---|---|
| `v` | string | — | Scheme tag, always `"cse-v2"`. |
| `alg` | string | — | `"AES-256-GCM"` (data + key-wrap algorithm). |
| `recipients[]` | array | — | DEK wrapped per recipient. Phase 1: exactly one, `type:"owner"`. |
| `recipients[].type` | string | — | `"owner"` now; a TEE recipient is the Phase-2 (`ecdh-tee-v1`) seam. |
| `recipients[].wrappedDek` | b64 | 32 | DEK encrypted under the KWK. |
| `recipients[].nonce` | b64 | 12 | GCM nonce for the DEK wrap. |
| `recipients[].tag` | b64 | 16 | GCM tag for the DEK wrap. |
| `iv` | b64 | 12 | GCM nonce for the data encryption. |
| `ct` | b64 | = plaintext len | Ciphertext (GCM is a stream cipher: same length as plaintext). |
| `tag` | b64 | 16 | GCM tag for the data encryption (covers the AAD). |

## Seal (plaintext + KWK + key → envelope)

1. `dek = CSPRNG(32)`; `iv = CSPRNG(12)`.
2. `ct, tag = AES-256-GCM.Encrypt(key=dek, nonce=iv, plaintext, aad=AAD(key))` → `ct` (= plaintext length), `tag` (16).
3. `wrapNonce = CSPRNG(12)`.
4. `wrappedDek, wrapTag = AES-256-GCM.Encrypt(key=KWK, nonce=wrapNonce, plaintext=dek, aad=none)` → `wrappedDek` (32), `wrapTag` (16).
5. Assemble the JSON above with `recipients=[{type:"owner", wrappedDek, nonce:wrapNonce, tag:wrapTag}]`, `iv`, `ct`, `tag`.
6. UTF-8 encode the JSON → that byte string is the envelope. (Zero the DEK from memory after use.)

## Open (envelope + KWK + key → plaintext)

1. Parse JSON; require `v == "cse-v2"` (reject otherwise — this is what rejects a `cse-v1` envelope cleanly).
2. Pick the recipient with `type == "owner"`.
3. `dek = AES-256-GCM.Decrypt(key=KWK, nonce=recipient.nonce, ciphertext=recipient.wrappedDek, tag=recipient.tag, aad=none)` — **throws on a wrong key or tampering** (GCM auth).
4. `plaintext = AES-256-GCM.Decrypt(key=dek, nonce=iv, ciphertext=ct, tag=tag, aad=AAD(key))` — throws on tampering **or on a wrong key name**.
5. Return `plaintext`. (Zero the DEK.)

## Interop test vector

Produced by the TypeScript implementation (`@arkade-os/sync`) and opened by the C# reference
implementation's test, so it pins the wire format *and* the exact AAD bytes across languages. A new
SDK should open this before trusting its own round-trip: two implementations can each be internally
consistent and still be mutually unreadable.

```
KWK (hex)  4b2f8a1c6d3e5f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8
key        swap:interop
plaintext  {"id":"swap-interop","preimage":"deadbeef"}
```

Envelope (base64 of the UTF-8 JSON bytes, i.e. exactly what goes in a commit op's `value`):

```
eyJ2IjoiY3NlLXYyIiwiYWxnIjoiQUVTLTI1Ni1HQ00iLCJyZWNpcGllbnRzIjpbeyJ0eXBlIjoib3duZXIiLCJ3cmFwcGVk
RGVrIjoiZEZyQVB4a05XTm9PVlZKdGRvYnR2ZDQxK0FLc3NVQmVPaDF0UTF6SWp1dz0iLCJub25jZSI6IkdmSjZURnovWnJp
UkpSRVciLCJ0YWciOiIvSW82STVCWis5eXp1WkpncUdPV3N3PT0ifV0sIml2IjoiMGNqa0s3VTVyVXBKY0VzeSIsImN0Ijoi
QUJMNTUvM1RGbWs4Z254bk5EeXZMZUE1a2UzZERZUkEzVW5HM1FiOVRBZ2tydzhKWTQ5SVBnR3JWdz09IiwidGFnIjoiNlZN
Wm1GaFFNTUdpQ3orNnNhZUN3QT09In0=
```

(Line-wrapped for readability — concatenate before decoding.) Opening it with `key = "contract:other"`
must **fail**; that is the binding working.

## Notes & guarantees

- **Integrity / tamper-evidence** comes from GCM auth tags — flipping any ciphertext byte makes `Open` throw. There is no separate signature on the envelope.
- **Key binding**: the data tag covers `AAD(key)`, so an envelope only opens under the bucket key it was sealed for. A server can still *return* the wrong record — nothing prevents that — but the client detects it, because it authenticates against the key it asked for. Detection, not prevention.
- **Keys are not secret.** The server stores bucket keys in clear (it needs them for per-key CAS), and they are often structural — `contract:{script}` carries the script. Keys are metadata; only values are confidential.
- **No rollback protection**: see [What changed](#what-changed-from-cse-v1). A server can still serve a stale-but-genuine envelope for the right key.
- **DEK granularity** (per-record vs per-bucket) is a client choice — the server is agnostic; it only ever sees the opaque bytes.
- **Forward path**: `ecdh-tee-v1` (Phase 2) adds a second `recipients[]` entry (the enclave's ECDH-wrapped DEK) so recovery is possible without the seed; the record shape doesn't change, so the server needs no migration. A TEE recipient wraps the same DEK, so the data AAD is unaffected.

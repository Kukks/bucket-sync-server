# bucket-sync-server

Generic, end-to-end-encrypted backup / restore / sync server — a schema-agnostic, encrypted
key-value **bucket sync protocol**. Interface-driven C# (.NET 10). The server stores **opaque
ciphertext** only — it never reads value contents, so it stays agnostic to whatever a client stores.
See the design spec in `docs/superpowers/specs/` and the Phase 1 plan in `docs/superpowers/plans/`.

## Build & test

```bash
dotnet build
dotnet test                               # all projects (Postgres + e2e tests need Docker running)
dotnet test tests/BucketSync.Tests        # fast, in-memory only (no Docker)
```

## Run

In-memory backend (no database; state is lost on restart — for local dev only):

```bash
dotnet run --project src/BucketSync.Api
```

Postgres backend:

```bash
Backend=Postgres \
ConnectionStrings__Postgres="Host=localhost;Username=postgres;Password=postgres;Database=bucketsync" \
dotnet run --project src/BucketSync.Api
```

Migrations are applied automatically at startup when `Backend=Postgres`.

### CORS

No CORS headers are sent unless `Cors__AllowedOrigins` is set, so an unconfigured server behaves
exactly as it did before the setting existed. Set it to a comma-separated origin list, or `*`:

```bash
Cors__AllowedOrigins="https://wallet.example,https://admin.example" \
dotnet run --project src/BucketSync.Api
```

Credentials are deliberately never enabled: clients authenticate with an explicit `Authorization`
header rather than cookies, so a wildcard origin stays legal. Preflight accepts any request header,
which covers `Authorization` and SSE's `Last-Event-ID`.

## Docker

Two images are provided. Both listen on `:8080`, run as a non-root user, and default to the
in-memory backend (`GET /health` → 200).

```bash
# Framework-dependent (fast to build)
docker build -t bucketsync .
docker run -p 8080:8080 bucketsync

# NativeAOT (self-contained native binary — smaller image, faster cold start; slower ILC build)
docker build -f Dockerfile.aot -t bucketsync-aot .
docker run -p 8080:8080 bucketsync-aot
```

Postgres backend (either image) — pass config as environment variables:

```bash
docker run -p 8080:8080 \
  -e Backend=Postgres \
  -e ConnectionStrings__Postgres="Host=host.docker.internal;Username=postgres;Password=postgres;Database=bucketsync" \
  bucketsync
```

CI builds and tests on every push and publishes the **NativeAOT** image to GHCR on `main`.

## Protocol (v1)

The full machine-readable spec is generated at build time to [`docs/openapi.json`](docs/openapi.json)
(OpenAPI 3.1), including every response status code and body schema — the 409 CAS-conflict body
included. There is no runtime `/openapi` endpoint — runtime schema generation isn't NativeAOT-safe,
so the document is produced at build instead.

| Method | Route | Auth | Purpose |
|---|---|---|---|
| POST | `/v1/auth/{scheme}/challenge` | none | → `{nonce, expiresAt}` (passkey also returns `rpId`) |
| POST | `/v1/auth/{scheme}/register` | optional bearer | prove a credential → **creates a bucket** (no bearer; 409 if it already exists) or **adds it** to your bucket (bearer; 204) |
| POST | `/v1/auth/{scheme}/verify` | none | authenticate a registered credential → `{token, expiresAt}` (401 if unknown) |
| DELETE | `/v1/auth/session` | bearer | revoke current session |
| GET | `/v1/bucket/head` | bearer | → `{currentSeq, contentHash}` |
| POST | `/v1/bucket/get` | bearer | `{keys[]}` → `{entries[]}` |
| POST | `/v1/bucket/commit` | bearer | `{ops[]}` → `CommitResponse`; **409** on CAS conflict |
| GET | `/v1/bucket/diff?since=N&limit=M` | bearer | → `{entries[], nextSeq, hasMore}` (`limit` = max commits) — the sync cursor |
| GET | `/v1/bucket/changes?since=<rfc3339>&limit=M` | bearer | → `{entries[], nextSince, hasMore}` — time-based **audit** query (approximate; not a sync cursor) |
| GET | `/v1/bucket/stream` | bearer | SSE; `Last-Event-ID: N` resumes; emits new `seq` values |

`value` fields are base64 in JSON and **opaque** to the server. A reference client-side envelope library (`src/BucketSync.Cse`, `CseV2Envelope.Seal/Open`) produces these `cse-v2` values; the server runtime never references it. The wire format is documented in [`docs/cse-v2.md`](docs/cse-v2.md) for non-C# SDKs, along with a cross-language interop test vector.

`cse-v2` binds each envelope to the bucket key it is stored under (GCM AAD). A server can still return one key's ciphertext for a read of another, but `Open` authenticates against the requested key and rejects it — the guarantee is client-side detection, not server-side prevention. `cse-v1` did not bind at all, and is gone; the schemes are not interchangeable and `Open` rejects a v1 envelope by its `v` tag. Record **keys** are stored in clear (the server needs them for CAS), so treat them as metadata, not secrets.

### Auth — pluggable schemes

`{scheme}` is `schnorr` or `passkey`. A scheme proves a *credential*; the server maps
`(scheme, credentialId)` → a bucket, so a bucket is reachable by a **set** of credentials of any
scheme. `register` with no bearer creates a bucket (409 if the credential already exists); `register`
with a bearer adds the credential to your current bucket; `verify` authenticates a registered one.
`bucketId` is an opaque server-side id — never client-supplied.

- **`schnorr`** — secp256k1 / BIP-340. The credential is the x-only pubkey, proven by a signature over
  `SHA-256("bucket-sync:auth:v1" || nonceBytes)`. Body `{pubkey, nonce, signature, device?}` (hex).
- **`passkey`** — WebAuthn (ES256). `register` → `{nonce, clientDataJSON, attestationObject}`;
  `verify` → `{nonce, credentialId, clientDataJSON, authenticatorData, signature}` (binary fields
  base64url). Attestation is not verified; the assertion is checked against the registered COSE key.

### Client sync loop

`head` → if behind, `diff(since=cursor)` until caught up → open `stream` to tail →
on local change `commit`; on `409` re-`diff`, merge, retry.

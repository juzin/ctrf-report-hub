# CTRF Report Hub

A self-hosted service that stores [CTRF](https://ctrf.io) test reports from CI or manual upload, shows them in a web UI, and merges several reports into one new, spec-valid CTRF document.

- **API** for CI uploads (JSON or multipart, gzip supported), listing, test queries, merges and stateless tools. OpenAPI at `/api/v1/openapi.json`, interactive docs at `/api/docs`.
- **Blazor UI** (MudBlazor): projects, reports list with filters, report detail with a test table and test drawer, upload page, merge wizard with live preview, project settings.
- **CTRF library** (`CtrfHub.Core`): C# model of CTRF 0.3.0 that keeps unknown fields, validation against the official JSON schema, and the merge engine.
- **Storage**: PostgreSQL (EF Core, binary `COPY` for test rows) plus the original document kept byte for byte on disk.

Stack: .NET 11, ASP.NET Core minimal APIs, Blazor Server, MudBlazor, EF Core 11 + Npgsql, JsonSchema.Net, xUnit v3, Testcontainers.

## Run with Docker

```bash
docker compose up -d --build
```

Open http://localhost:8080. Data lives in the `pgdata` and `blobs` volumes. Put your own reverse proxy (nginx, Traefik, Caddy) with TLS in front; the app honours `X-Forwarded-*` headers.

| Variable | Default | Meaning |
|---|---|---|
| `DATABASE_URL` | – | `postgres://user:pass@host:5432/db` or an Npgsql connection string (`ConnectionStrings__Default` also works) |
| `BLOB_STORE` | `fs` | Where original documents are kept (only `fs` for now) |
| `BLOB_PATH` | `data/blobs` | Folder for the `fs` store |
| `AUTH_MODE` | `none` | Only `none` today (see below) |
| `MAX_UPLOAD_MB` | `100` | Max request size, also after gzip decompression |
| `AUTO_CREATE_PROJECTS` | `true` | Create a project on its first upload |
| `MIGRATE_ON_START` | `true` | Apply EF Core migrations at startup |
| `PATH_BASE` | – | Serve under a sub-path, e.g. `/ctrf` |

## Upload from CI

```bash
curl -fsS -X POST "$CTRF_HUB/api/v1/projects/web-app/reports?label=nightly" \
  -H "Content-Type: application/json" -H "Content-Encoding: gzip" \
  --data-binary @<(gzip -c ctrf/ctrf-report.json)
```

Returns `201` with the report id and a link to the UI, or `200` when the same bytes were already uploaded (CI retries are safe). Invalid documents get `422` with RFC 9457 problem details and JSON pointers.

Several shards at once, merged on upload:

```bash
curl -fsS -X POST "$CTRF_HUB/api/v1/projects/web-app/reports?merge=true&strategy=combine" \
  -F files=@shard-1.json -F files=@shard-2.json
```

## Validation

Documents are checked against the official CTRF JSON schema (embedded in `CtrfHub.Core/Schema`).

- **Lenient (default)**: only problems that prevent indexing are rejected (not JSON, wrong `reportFormat`, missing `results.tool/summary/tests`, wrong value types). Other schema violations, such as unknown properties or `specVersion: "0.0.0"`, are stored as warnings and shown on the report.
- **Strict** (per project setting): any schema violation rejects the upload.

Unknown properties are never dropped. The original file is stored unchanged, and the C# model keeps them on a round trip.

## Merging

A merge always creates a new report; inputs are never changed.

- **Combine** (shards, parallel jobs): every test is kept. Tests are collapsed only when they share a test key and an `executionId` (the spec's marker for attempts of one execution), or when *dedupe* is switched on.
- **Rerun** (rerun failed tests): one result per test; the latest execution is final, earlier ones become `retryAttempts` (renumbered from 1), and a pass after a failure is marked `flaky`.

The summary is recomputed from the merged tests (`start` = min, `stop` = max, `duration` = wall clock). Environment fields are kept when all inputs agree; conflicts are left out and listed in the preview. `shardId`, `insights` and `baseline` are dropped. Lineage goes into `provenance.inputs` (when all inputs have a `reportId`, per spec 20.1) and into `extra["ctrfhub/merge"]`, with the sum of input durations as `cpuDuration`. Unknown properties from inputs are moved into `extra["ctrfhub/unmapped"]` so the merged document is spec-valid.

Test identity (for merge and later history): the CTRF `testId` when present, otherwise a hash of file path, suite path, name, browser, device and parameters.

## Authentication

There is no login yet. Every request still goes through the ASP.NET Core authentication and authorization pipeline: a `NoAuth` handler signs each request in as a built-in anonymous admin, and every endpoint and page requires a policy (`reports.read`, `reports.write`, `reports.delete`, `projects.admin`). Application code reads the user only through `ICurrentUser`, and reports store `created_by`. Adding login later means registering a real scheme (OIDC for the UI, API tokens for CI) and switching `AUTH_MODE`.

An `Authorization: Bearer <token>` header is accepted and ignored today, so CI can send it already.

Until then anyone who can reach the server can upload and delete: keep it on an internal network, or add basic auth or an IP allowlist at the reverse proxy.

## Development

```bash
docker compose -f docker-compose.dev.yml up -d   # PostgreSQL on localhost:5432
dotnet run --project src/CtrfHub.Api             # http://localhost:5233
dotnet test --project tests/CtrfHub.Core.Tests   # unit tests
dotnet test --project tests/CtrfHub.Api.Tests    # API tests against a Testcontainers PostgreSQL (needs Docker)
```

New migration: `dotnet tool restore && dotnet ef migrations add <Name> --project src/CtrfHub.Infrastructure --output-dir Data/Migrations`.

| Project | Contents |
|---|---|
| `src/CtrfHub.Core` | CTRF model, schema validation, normaliser, test key, merge engine |
| `src/CtrfHub.Infrastructure` | EF Core model and migrations, blob store, ingestion, queries, merge service |
| `src/CtrfHub.Web` | Blazor components and pages (Razor class library) |
| `src/CtrfHub.Api` | Host: endpoints, auth, OpenAPI, health checks |
| `tests/` | Unit tests (official spec examples) and API integration tests |

Not in this first version yet (see the design): S3/MinIO blob store, background indexing for very large files, run grouping, test history, trends, compare view, API tokens and login, retention job, CLI tool.

# CLAUDE.md

Guidance for Claude Code (and humans) working in this repository.

## What this is

CTRF Report Hub: a self-hosted service that stores [CTRF](https://ctrf.io) test reports (from CI or manual upload), shows them in a Blazor UI, and merges several reports into one new, spec-valid CTRF document. See `README.md` for user-facing docs. The original design: https://claude.ai/artifact/G7oxAbwa5JAPk4HWionMNi

Stack: .NET 11 / C#, ASP.NET Core minimal APIs, Blazor Server (interactive server render mode) with MudBlazor, EF Core 11 + Npgsql (PostgreSQL 17), JsonSchema.Net, xUnit v3 on Microsoft.Testing.Platform, Testcontainers. Self-hosted via `docker-compose.yml` (app + Postgres).

## Layout

| Path | Contents |
|---|---|
| `src/CtrfHub.Core` | CTRF model (`Model/CtrfModels.cs`), JSON (`Serialization/CtrfJson.cs`, source-generated), validation (`Validation/`), test identity + summary (`Analysis/`), merge engine (`Merge/CtrfMerger.cs`). No ASP.NET or DB dependencies. Official schema embedded at `Schema/ctrf.schema.json`. |
| `src/CtrfHub.Infrastructure` | EF Core `CtrfHubDbContext`, entities and migrations (`Data/`), blob store (`Blobs/`), application services (`Services/`: ingestion, queries, merge, projects), auth policy names (`Auth/Policies.cs`). |
| `src/CtrfHub.Web` | Razor class library: Blazor `App`, `Routes`, layout, pages and shared components; `wwwroot/app.css`. |
| `src/CtrfHub.Api` | The host: `Program.cs`, minimal API endpoints (`Endpoints/`), auth setup (`Auth/AuthSetup.cs`), health check. Serves both the API and the Blazor UI. |
| `tests/CtrfHub.Core.Tests` | Unit tests; `Fixtures/` holds the official CTRF spec example files. |
| `tests/CtrfHub.Api.Tests` | Integration tests via `WebApplicationFactory` + Testcontainers PostgreSQL (needs Docker). |
| `.github/workflows/pr-validation.yml` | PR validation: restore, build, unit tests, API tests. |

## Commands

```bash
docker compose -f docker-compose.dev.yml up -d      # local PostgreSQL on 127.0.0.1:5432
dotnet run --project src/CtrfHub.Api                # http://localhost:5233 (migrations run on start)
dotnet build CtrfHub.slnx
dotnet test --project tests/CtrfHub.Core.Tests      # unit tests
dotnet test --project tests/CtrfHub.Api.Tests       # integration tests (Docker required)
docker compose up -d --build                        # full stack on http://localhost:8080
dotnet tool restore
dotnet ef migrations add <Name> --project src/CtrfHub.Infrastructure --output-dir Data/Migrations
```

- Tests run on Microsoft.Testing.Platform (set in `global.json`), so use `dotnet test --project <csproj>`; the old VSTest style (`dotnet test <path>` without `--project`) fails.
- Package versions are central in `Directory.Packages.props`; common properties in `Directory.Build.props` (net11.0, nullable, invariant globalization).
- Config: `DATABASE_URL` (URL or Npgsql string) or `ConnectionStrings:Default`, `BLOB_PATH`, `MAX_UPLOAD_MB`, `AUTH_MODE` (only `none`), `AUTO_CREATE_PROJECTS`, `MIGRATE_ON_START`, `PATH_BASE`.

## Conventions and key decisions

- **CTRF fidelity**: never drop unknown properties. Every model class derives from `CtrfObject` with `[JsonExtensionData] Unknown`. The original uploaded bytes are stored unchanged in the blob store and served by `GET /api/v1/reports/{id}/ctrf`.
- **Model vs schema**: C# types are hand-written from the official schema. `SchemaCoverageTests` fails if a schema property has no C# property. When updating the schema, update the model until that test passes.
- **Validation**: lenient by default (only structural problems that prevent indexing are errors; other schema issues become stored warnings); strict per project. Logic is in `CtrfDocumentReader`.
- **Documents this server writes** (merges) must be spec-valid: `SpecNormalizer` moves unknown properties into `extra["ctrfhub/unmapped"]`. Our extension keys use the `ctrfhub/` prefix (never `ctrf.` / `ctrf/`, which the spec reserves).
- **Merge rules** (`CtrfMerger`): inputs are immutable; summary always recomputed; Combine collapses only tests sharing test key + `executionId` (or with dedupe); Rerun collapses by test key with the latest execution final and earlier ones as renumbered `retryAttempts`; `provenance` only when every input has a `reportId` (spec 20.1). Test identity is `TestKey.For` (testId, else hash of path/suite/name/browser/device/parameters).
- **Reports are immutable**: never edit a stored report; derive a new one.
- **Bulk inserts**: test rows go in with Npgsql binary `COPY` (`ReportIngestionService.BulkInsertTestsAsync`), not EF `Add`. Keep the column list in sync with `TestResultRow` and the migration.
- **Auth-ready, no login yet**: every API endpoint and Blazor page must declare a policy from `Policies` (`reports.read`, `reports.write`, `reports.delete`, `projects.admin`) via `RequireAuthorization(...)` / `[Authorize(Policy = ...)]`; use `AuthorizeView` for UI actions. A `NoAuth` handler signs everyone in as an anonymous admin. Read the user only through `ICurrentUser`. A `Bearer` header must keep being accepted and ignored.
- **Blazor data access**: pages call services through `AppServices.Run<TService, T>(...)`, which creates a DI scope per call (a circuit is long-lived and a shared DbContext is not thread-safe). Do not inject `CtrfHubDbContext` or scoped services directly into components.
- **API style**: minimal APIs grouped under `/api/v1`; errors as RFC 9457 problem details (`Problems.Validation` with JSON pointers; `ServiceException` maps to status codes in `Program.cs`). Parse enum query parameters case-insensitively with `QueryEnum.TryParse` (minimal API enum binding is case-sensitive). Do not put several `.Accepts<>()` calls on one endpoint (it causes 415); list all content types in one call.
- **Static assets**: the host has `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>` because the components live in the RCL; without it `blazor.web.js` returns 404. Reference assets with `@Assets[...]` in `App.razor`.
- **.gitignore gotcha**: macOS file systems are case-insensitive, so an unanchored `data/` pattern also ignores `src/CtrfHub.Infrastructure/Data`. Keep ignore rules for local data anchored (`/data/`).
- Write tests for new behaviour: merge and validation rules in `CtrfHub.Core.Tests`, endpoint behaviour in `CtrfHub.Api.Tests`.

## Git workflow

- Never commit, push or open a PR unless Pavel explicitly asks for it in the current request. Work on a feature branch from `main`, never directly on `main`.
- Commit messages: imperative subject, short body explaining why.
- PR validation (`pr-validation.yml`) must stay green: build plus unit and API tests.

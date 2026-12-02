using System.ComponentModel;
using System.Text.Json;
using CtrfHub.Core.Merge;
using CtrfHub.Core.Validation;
using CtrfHub.Infrastructure.Auth;
using CtrfHub.Infrastructure.Data;
using CtrfHub.Infrastructure.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CtrfHub.Api.Endpoints;

public sealed record IngestResponse(
    Guid Id,
    string Status,
    string Url,
    string WebUrl,
    SummaryDto Summary,
    IReadOnlyList<ValidationIssue> Warnings);

public sealed record FileIngestResult(
    string FileName,
    string Status,
    Guid? Id,
    string? WebUrl,
    SummaryDto? Summary,
    IReadOnlyList<ValidationIssue> Warnings,
    IReadOnlyList<ValidationIssue> Errors);

public sealed record MultiIngestResponse(IReadOnlyList<FileIngestResult> Files, IngestResponse? Merged, MergePreview? MergePreview);

public sealed record CreateMergeBody(
    [property: Description("Ids of stored reports of this project (at least two).")] Guid[] ReportIds,
    MergeStrategy Strategy = MergeStrategy.Combine,
    [property: Description("Combine only: also collapse tests with the same key but no shared executionId.")] bool Dedupe = false,
    [property: Description("Written to results.environment.reportName of the new report.")] string? Name = null,
    string[]? Labels = null);

public sealed record CreatedMerge(IngestResponse Report, MergePreview Preview);

internal static class ReportEndpoints
{
    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder api)
    {
        var projectReports = api.MapGroup("/projects/{project}").WithTags("Reports");

        projectReports.MapPost("/reports", UploadAsync)
            .RequireAuthorization(Policies.ReportsWrite)
            .Accepts<JsonElement>("application/json", "multipart/form-data")
            .Produces<IngestResponse>(StatusCodes.Status201Created)
            .Produces<IngestResponse>(StatusCodes.Status200OK)
            .Produces<MultiIngestResponse>(StatusCodes.Status207MultiStatus)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Upload CTRF report(s)")
            .WithDescription("""
                Send one CTRF document as the JSON body (Content-Encoding: gzip is supported), or several files as
                multipart/form-data. Re-uploading identical bytes returns the existing report with 200, so CI retries are safe.
                With multipart and merge=true, the uploaded files are also merged into one new report.
                An `Authorization: Bearer <token>` header is accepted and ignored until authentication is switched on.
                """);

        projectReports.MapGet("/reports", ListAsync)
            .RequireAuthorization(Policies.ReportsRead)
            .Produces<Page<ReportListItem>>()
            .WithSummary("List reports of a project (newest first, cursor pagination)");

        projectReports.MapPost("/merges", CreateMergeAsync)
            .RequireAuthorization(Policies.ReportsWrite)
            .WithTags("Merges")
            .WithSummary("Merge stored reports into a new report");

        projectReports.MapPost("/merges/preview", PreviewMergeAsync)
            .RequireAuthorization(Policies.ReportsRead)
            .WithTags("Merges")
            .WithSummary("Preview a merge without storing anything");

        var reports = api.MapGroup("/reports/{id:guid}").WithTags("Reports");

        reports.MapGet("", GetAsync).RequireAuthorization(Policies.ReportsRead)
            .WithSummary("Report metadata, summary, environment, warnings and lineage");
        reports.MapGet("/ctrf", DownloadAsync).RequireAuthorization(Policies.ReportsRead)
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .WithSummary("The CTRF document exactly as uploaded (or as generated, for merges)");
        reports.MapGet("/tests", ListTestsAsync).RequireAuthorization(Policies.ReportsRead)
            .Produces<Page<TestListItem>>()
            .WithSummary("Tests of a report with filters");
        reports.MapGet("/tests/{testId:long}", GetTestAsync).RequireAuthorization(Policies.ReportsRead)
            .WithSummary("Full CTRF test object: trace, stdout/stderr, steps, retry attempts, attachments");
        reports.MapDelete("", DeleteAsync).RequireAuthorization(Policies.ReportsDelete)
            .WithSummary("Delete a report (merged reports built from it keep their own copy)");

        return api;
    }

    private static async Task<IResult> UploadAsync(
        string project,
        HttpRequest request,
        ReportIngestionService ingestion,
        MergeService merges,
        IConfiguration config,
        [FromQuery(Name = "label")] string[]? labels,
        [FromQuery] bool merge = false,
        [FromQuery, Description("combine (default) or rerun")] string? strategy = null,
        CancellationToken ct = default)
    {
        if (!QueryEnum.TryParse(strategy, MergeStrategy.Combine, out var mergeStrategy))
            return Problems.Validation("strategy must be 'combine' or 'rerun'.", []);

        var options = new IngestOptions
        {
            Labels = labels ?? [],
            Source = ReportSource.Api,
            CreateProjectIfMissing = config.GetValue("AUTO_CREATE_PROJECTS", true),
        };

        if (!request.HasFormContentType)
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, ct);
            if (body.Length == 0) return Problems.Validation("Request body is empty.", []);

            var outcome = await ingestion.IngestAsync(project, body.GetBuffer().AsMemory(0, (int)body.Length), options, ct);
            return ToResult(outcome, request);
        }

        var form = await request.ReadFormAsync(ct);
        if (form.Files.Count == 0) return Problems.Validation("No files in the multipart request.", []);

        var files = new List<FileIngestResult>();
        var stored = new List<Guid>();
        foreach (var file in form.Files)
        {
            await using var stream = file.OpenReadStream();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            var outcome = await ingestion.IngestAsync(project, ms.GetBuffer().AsMemory(0, (int)ms.Length),
                options with { FileName = file.FileName, Source = ReportSource.Api }, ct);
            if (outcome.Status == IngestStatus.ProjectNotFound) return ToResult(outcome, request);
            if (outcome.Report is { } r) stored.Add(r.Id);
            files.Add(new FileIngestResult(
                file.FileName,
                outcome.Status.ToString().ToLowerInvariant(),
                outcome.Report?.Id,
                outcome.Report is null ? null : Links.Web(request, outcome.Report),
                outcome.Report?.Summary,
                outcome.Warnings,
                outcome.Errors));
        }

        IngestResponse? merged = null;
        MergePreview? preview = null;
        if (merge && stored.Distinct().Count() >= 2)
        {
            var result = await merges.MergeAsync(project, new MergeRequest(stored.Distinct().ToList(), mergeStrategy, Labels: labels), store: true, ct);
            merged = ToResponse(result.Report!, "created", [], request);
            preview = result.Preview;
        }

        var status = files.All(f => f.Status == "invalid") ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status207MultiStatus;
        return Results.Json(new MultiIngestResponse(files, merged, preview), statusCode: status);
    }

    private static async Task<IResult> ListAsync(
        string project,
        ReportQueryService queries,
        string? branch, string? label, string? runId, string? tool, string? environment, bool? hasFailures,
        DateTimeOffset? from, DateTimeOffset? to,
        [Description("api, upload or merge")] string? source, string? q,
        string? cursor, int limit = 50, CancellationToken ct = default)
    {
        ReportSource? sourceFilter = null;
        if (source is not null)
        {
            if (!QueryEnum.TryParse<ReportSource>(source, default, out var parsed))
                return Problems.Validation("source must be api, upload or merge.", []);
            sourceFilter = parsed;
        }

        var filter = new ReportFilter
        {
            Branch = branch, Label = label, RunId = runId, Tool = tool, Environment = environment,
            HasFailures = hasFailures, From = from, To = to, Source = sourceFilter, Search = q,
        };
        return Results.Ok(await queries.ListAsync(project.ToLowerInvariant(), filter, limit, cursor, ct: ct));
    }

    private static async Task<Results<Ok<ReportDetail>, NotFound>> GetAsync(Guid id, ReportQueryService queries, CancellationToken ct) =>
        await queries.GetAsync(id, ct) is { } r ? TypedResults.Ok(r) : TypedResults.NotFound();

    private static async Task<IResult> DownloadAsync(Guid id, ReportQueryService queries, CancellationToken ct)
    {
        if (await queries.OpenOriginalAsync(id, ct) is not var (stream, name)) return Results.NotFound();
        return Results.Stream(stream, "application/json", name);
    }

    private static async Task<IResult> ListTestsAsync(
        Guid id,
        ReportQueryService queries,
        [FromQuery(Name = "status"), Description("passed, failed, skipped, pending, other (repeat or comma separate)")] string[]? statuses,
        string? q, string? suite, string? tag, bool? flaky,
        [Description("severity (failures first, default), position, name or duration")] string? sort = null,
        bool desc = false,
        [Description("Cursor from nextCursor; implies position order")] string? cursor = null,
        int limit = 100, CancellationToken ct = default)
    {
        if (!QueryEnum.TryParse(sort, TestSort.Severity, out var testSort))
            return Problems.Validation("sort must be severity, position, name or duration.", []);

        var filter = new TestFilter
        {
            Statuses = statuses?.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries)).ToList(),
            Search = q, Suite = suite, Tag = tag, Flaky = flaky, Sort = testSort, Descending = desc,
        };
        return Results.Ok(await queries.ListTestsAsync(id, filter, limit, cursor, ct: ct));
    }

    private static async Task<Results<Ok<TestDetail>, NotFound>> GetTestAsync(Guid id, long testId, ReportQueryService queries, CancellationToken ct) =>
        await queries.GetTestAsync(id, testId, ct) is { } t ? TypedResults.Ok(t) : TypedResults.NotFound();

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(Guid id, ReportQueryService queries, CancellationToken ct) =>
        await queries.DeleteAsync(id, ct) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Created<CreatedMerge>> CreateMergeAsync(
        string project, CreateMergeBody body, MergeService merges, HttpRequest request, CancellationToken ct)
    {
        var outcome = await merges.MergeAsync(project.ToLowerInvariant(), ToRequest(body), store: true, ct);
        var response = ToResponse(outcome.Report!, "created", [], request);
        return TypedResults.Created(response.Url, new CreatedMerge(response, outcome.Preview));
    }

    private static async Task<Ok<MergePreview>> PreviewMergeAsync(string project, CreateMergeBody body, MergeService merges, CancellationToken ct) =>
        TypedResults.Ok((await merges.MergeAsync(project.ToLowerInvariant(), ToRequest(body), store: false, ct)).Preview);

    private static MergeRequest ToRequest(CreateMergeBody b) => new(b.ReportIds ?? [], b.Strategy, b.Dedupe, b.Name, b.Labels);

    private static IResult ToResult(IngestOutcome outcome, HttpRequest request) => outcome.Status switch
    {
        IngestStatus.Created => Results.Created(Links.Api(request, outcome.Report!.Id), ToResponse(outcome.Report!, "created", outcome.Warnings, request)),
        IngestStatus.Existing => Results.Ok(ToResponse(outcome.Report!, "existing", outcome.Warnings, request)),
        IngestStatus.ProjectNotFound => Results.Problem(statusCode: 404, title: "Project not found", detail: outcome.Errors[0].Message),
        _ => Problems.Validation("The document is not a valid CTRF report.", outcome.Errors),
    };

    private static IngestResponse ToResponse(ReportListItem r, string status, IReadOnlyList<ValidationIssue> warnings, HttpRequest request) =>
        new(r.Id, status, Links.Api(request, r.Id), Links.Web(request, r), r.Summary, warnings);
}

internal static class QueryEnum
{
    /// <summary>Case-insensitive enum parsing for query strings (?strategy=rerun).</summary>
    public static bool TryParse<T>(string? value, T fallback, out T result) where T : struct, Enum
    {
        result = fallback;
        if (string.IsNullOrWhiteSpace(value)) return true;
        return Enum.TryParse(value, ignoreCase: true, out result) && Enum.IsDefined(result);
    }
}

internal static class Links
{
    private static string Base(HttpRequest r) => $"{r.Scheme}://{r.Host}{r.PathBase}";

    public static string Api(HttpRequest r, Guid id) => $"{Base(r)}/api/v1/reports/{id}";

    public static string Web(HttpRequest r, ReportListItem report) => $"{Base(r)}/p/{report.ProjectSlug}/r/{report.Id}";
}

internal static class Problems
{
    /// <summary>RFC 9457 problem with JSON-pointer paths for each issue.</summary>
    public static IResult Validation(string detail, IReadOnlyList<ValidationIssue> issues) =>
        Results.Problem(
            statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Validation failed",
            detail: detail,
            type: "https://ctrf.io/docs/specification/overview",
            extensions: new Dictionary<string, object?>
            {
                ["errors"] = issues.Select(i => new { pointer = i.Path, detail = i.Message }).ToList(),
            });
}

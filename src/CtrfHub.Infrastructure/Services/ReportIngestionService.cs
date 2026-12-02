using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CtrfHub.Core.Analysis;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;
using CtrfHub.Core.Validation;
using CtrfHub.Infrastructure.Blobs;
using CtrfHub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace CtrfHub.Infrastructure.Services;

public sealed record IngestOptions
{
    public IReadOnlyList<string> Labels { get; init; } = [];
    public ReportSource Source { get; init; } = ReportSource.Api;
    public string? FileName { get; init; }

    /// <summary>Create the project on first upload instead of returning <see cref="IngestStatus.ProjectNotFound"/>.</summary>
    public bool CreateProjectIfMissing { get; init; } = true;
}

/// <summary>Validate, store the original bytes, and index a CTRF document in one go.</summary>
public sealed class ReportIngestionService(
    CtrfHubDbContext db,
    IBlobStore blobs,
    ProjectService projects,
    ICurrentUser user,
    ILogger<ReportIngestionService> logger)
{
    public async Task<IngestOutcome> IngestAsync(
        string projectSlug, ReadOnlyMemory<byte> content, IngestOptions options, CancellationToken ct = default)
    {
        var project = options.CreateProjectIfMissing
            ? await projects.GetOrCreateEntityAsync(projectSlug, ct)
            : await projects.FindEntityAsync(projectSlug, ct);
        if (project is null)
            return new IngestOutcome(IngestStatus.ProjectNotFound, null, [new("", $"Project '{projectSlug}' does not exist.")], []);

        // Idempotency: the same bytes uploaded again (e.g. a CI retry) return the existing report.
        var sha = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        var existing = await db.Reports.AsNoTracking()
            .Where(r => r.ProjectId == project.Id && r.Sha256 == sha)
            .Select(Mapping.ToListItem)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
            return new IngestOutcome(IngestStatus.Existing, existing, [], []);

        var read = CtrfDocumentReader.Read(content.Span, project.StrictValidation);
        if (!read.IsSuccess)
            return new IngestOutcome(IngestStatus.Invalid, null, read.Errors, []);

        var warnings = read.Warnings.ToList();
        if (read.Report!.ReportId is { } ctrfId &&
            await db.Reports.AnyAsync(r => r.ProjectId == project.Id && r.CtrfReportId == ctrfId, ct))
            warnings.Add(new ValidationIssue("/reportId",
                "Another stored report already has this reportId with different content (spec 5.3 expects a new reportId for changed content)."));

        var report = await StoreAsync(project, content, sha, read.Report, warnings, options, [], ct);
        return new IngestOutcome(IngestStatus.Created, Mapping.ListItem(report, project.Slug), [], warnings);
    }

    /// <summary>Stores an already validated document. Also used for merged reports (with lineage).</summary>
    internal async Task<Report> StoreAsync(
        Project project,
        ReadOnlyMemory<byte> content,
        string sha,
        CtrfReport doc,
        IReadOnlyList<ValidationIssue> warnings,
        IngestOptions options,
        IReadOnlyList<Guid> sourceReportIds,
        CancellationToken ct)
    {
        var report = BuildReport(project, doc, content.Length, sha, warnings, options);
        await blobs.PutAsync(report.BlobKey, content, ct);

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.Reports.Add(report);
            for (var i = 0; i < sourceReportIds.Count; i++)
                db.ReportLineage.Add(new ReportLineage { MergedReportId = report.Id, SourceReportId = sourceReportIds[i], Position = i });
            await db.SaveChangesAsync(ct);
            await BulkInsertTestsAsync(report.Id, doc.Results.Tests, ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            db.ChangeTracker.Clear();
            await blobs.DeleteAsync(report.BlobKey, CancellationToken.None);
            throw;
        }

        logger.LogInformation("Stored report {ReportId} in project {Project}: {Tests} tests, {Failed} failed, source {Source}",
            report.Id, project.Slug, report.Tests, report.Failed, report.Source);
        return report;
    }

    private Report BuildReport(
        Project project, CtrfReport doc, int size, string sha, IReadOnlyList<ValidationIssue> warnings, IngestOptions options)
    {
        var results = doc.Results;
        var summary = results.Summary;
        var env = results.Environment;
        var timestamp = DateTimeOffset.TryParse(doc.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
            ? ts.ToUniversalTime()
            : (DateTimeOffset?)null;
        var uploadedAt = DateTimeOffset.UtcNow;
        var occurredAt = timestamp
            ?? (summary.Start > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(summary.Start) : uploadedAt);

        // Counts are recomputed from the tests: the stored numbers must match what the UI lists.
        var computed = SummaryCalculator.Compute(results.Tests, summary.Start, summary.Stop);
        var id = Guid.CreateVersion7();

        return new Report
        {
            Id = id,
            ProjectId = project.Id,
            CtrfReportId = doc.ReportId,
            RunId = doc.RunId,
            SpecVersion = doc.SpecVersion,
            ToolName = results.Tool.Name,
            ToolVersion = results.Tool.Version,
            GeneratedBy = doc.GeneratedBy,
            Timestamp = timestamp,
            OccurredAt = occurredAt,
            UploadedAt = uploadedAt,
            Start = summary.Start,
            Stop = summary.Stop,
            Duration = summary.Duration ?? Math.Max(0, summary.Stop - summary.Start),
            Tests = computed.Tests,
            Passed = computed.Passed,
            Failed = computed.Failed,
            Skipped = computed.Skipped,
            Pending = computed.Pending,
            Other = computed.Other,
            Flaky = computed.Flaky ?? 0,
            ReportName = env?.ReportName,
            AppName = env?.AppName,
            AppVersion = env?.AppVersion,
            Branch = env?.BranchName,
            Commit = env?.Commit,
            BuildName = env?.BuildName,
            BuildNumber = env?.BuildNumber,
            BuildUrl = env?.BuildUrl,
            RepositoryName = env?.RepositoryName,
            RepositoryUrl = env?.RepositoryUrl,
            TestEnvironment = env?.TestEnvironment,
            Environment = env is null ? null : CtrfJson.ToJsonObject(env).ToJsonString(),
            RunErrors = results.Errors is { Count: > 0 } errors ? CtrfJson.Serialize(errors) : null,
            RunErrorCount = results.Errors?.Count ?? 0,
            Warnings = warnings.Count > 0 ? JsonSerializer.Serialize(warnings) : null,
            WarningCount = warnings.Count,
            Source = options.Source,
            FileName = options.FileName,
            BlobKey = $"reports/{project.Id:N}/{id:N}.json",
            SizeBytes = size,
            Sha256 = sha,
            Labels = options.Labels.Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToArray(),
            CreatedBy = user.Name,
        };
    }

    /// <summary>Binary COPY: tens of thousands of rows per second, far faster than EF inserts.</summary>
    private async Task BulkInsertTestsAsync(Guid reportId, List<TestResult> tests, CancellationToken ct)
    {
        if (tests.Count == 0) return;
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();

        await using var writer = await conn.BeginBinaryImportAsync(
            """
            COPY test_results (report_id, position, test_key, test_id, execution_id, name, suite, file_path, status,
                raw_status, duration, start, stop, flaky, retries, message, trace, tags, type, browser, device, details)
            FROM STDIN (FORMAT BINARY)
            """, ct);

        for (var i = 0; i < tests.Count; i++)
        {
            var t = tests[i];
            await writer.StartRowAsync(ct);
            await writer.WriteAsync(reportId, NpgsqlDbType.Uuid, ct);
            await writer.WriteAsync(i, NpgsqlDbType.Integer, ct);
            await writer.WriteAsync(TestKey.For(t), NpgsqlDbType.Text, ct);
            await WriteText(writer, t.TestId, ct);
            await WriteText(writer, t.ExecutionId, ct);
            await WriteText(writer, t.Name, ct);
            await WriteArray(writer, t.Suite, ct);
            await WriteText(writer, t.FilePath, ct);
            await writer.WriteAsync(TestStatus.All.Contains(t.Status) ? t.Status : TestStatus.Other, NpgsqlDbType.Text, ct);
            await WriteText(writer, t.RawStatus ?? (TestStatus.All.Contains(t.Status) ? null : t.Status), ct);
            await writer.WriteAsync(t.Duration, NpgsqlDbType.Bigint, ct);
            await WriteLong(writer, t.Start, ct);
            await WriteLong(writer, t.Stop, ct);
            await writer.WriteAsync(SummaryCalculator.IsFlaky(t), NpgsqlDbType.Boolean, ct);
            await writer.WriteAsync(t.Retries ?? t.RetryAttempts?.Count ?? 0, NpgsqlDbType.Integer, ct);
            await WriteText(writer, Truncate(t.Message, 4000), ct);
            await WriteText(writer, Truncate(t.Trace, 20000), ct);
            await WriteArray(writer, t.Tags, ct);
            await WriteText(writer, t.Type, ct);
            await WriteText(writer, t.Browser, ct);
            await WriteText(writer, t.Device, ct);
            // PostgreSQL text and jsonb cannot hold NUL characters.
            await writer.WriteAsync(CtrfJson.Serialize(t).Replace("\\u0000", ""), NpgsqlDbType.Jsonb, ct);
        }

        await writer.CompleteAsync(ct);
    }

    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    private static Task WriteText(NpgsqlBinaryImporter w, string? value, CancellationToken ct) =>
        value is null ? w.WriteNullAsync(ct) : w.WriteAsync(value.Replace("\0", ""), NpgsqlDbType.Text, ct);

    private static Task WriteLong(NpgsqlBinaryImporter w, long? value, CancellationToken ct) =>
        value is null ? w.WriteNullAsync(ct) : w.WriteAsync(value.Value, NpgsqlDbType.Bigint, ct);

    private static Task WriteArray(NpgsqlBinaryImporter w, List<string>? value, CancellationToken ct) =>
        value is null ? w.WriteNullAsync(ct) : w.WriteAsync(value.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text, ct);
}

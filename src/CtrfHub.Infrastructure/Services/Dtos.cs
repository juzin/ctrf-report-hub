using System.Text.Json;
using CtrfHub.Core.Merge;
using CtrfHub.Core.Validation;
using CtrfHub.Infrastructure.Data;

namespace CtrfHub.Infrastructure.Services;

public sealed record Page<T>(IReadOnlyList<T> Items, int? Total, string? NextCursor);

public sealed record ProjectDto(
    Guid Id,
    string Slug,
    string Name,
    bool StrictValidation,
    int? RetentionDays,
    DateTimeOffset CreatedAt,
    int ReportCount,
    ReportListItem? LatestReport);

public sealed record SummaryDto(
    int Tests, int Passed, int Failed, int Skipped, int Pending, int Other, int Flaky,
    long Start, long Stop, long Duration)
{
    public static SummaryDto From(Report r) =>
        new(r.Tests, r.Passed, r.Failed, r.Skipped, r.Pending, r.Other, r.Flaky, r.Start, r.Stop, r.Duration);
}

public sealed record ReportListItem(
    Guid Id,
    string ProjectSlug,
    string? Name,
    string? CtrfReportId,
    string? RunId,
    string ToolName,
    string? ToolVersion,
    DateTimeOffset OccurredAt,
    DateTimeOffset UploadedAt,
    SummaryDto Summary,
    string? Branch,
    string? Commit,
    string? BuildName,
    long? BuildNumber,
    string? BuildUrl,
    string? TestEnvironment,
    ReportSource Source,
    string[] Labels,
    int WarningCount,
    int RunErrorCount);

public sealed record LineageItem(Guid ReportId, string? Name, DateTimeOffset? OccurredAt);

public sealed record ReportDetail(
    ReportListItem Report,
    string SpecVersion,
    string? GeneratedBy,
    string? FileName,
    long SizeBytes,
    string Sha256,
    string CreatedBy,
    JsonElement? Environment,
    JsonElement? RunErrors,
    IReadOnlyList<ValidationIssue> Warnings,
    IReadOnlyList<LineageItem> Sources,
    IReadOnlyList<LineageItem> MergedInto);

public sealed record TestListItem(
    long Id,
    int Position,
    string TestKey,
    string? TestId,
    string Name,
    string[]? Suite,
    string? FilePath,
    string Status,
    long Duration,
    bool Flaky,
    int Retries,
    string? Message,
    string[]? Tags,
    string? Browser);

public sealed record TestDetail(TestListItem Test, Guid ReportId, JsonElement Ctrf);

public enum IngestStatus
{
    Created,
    Existing,
    Invalid,
    ProjectNotFound,
}

public sealed record IngestOutcome(
    IngestStatus Status,
    ReportListItem? Report,
    IReadOnlyList<ValidationIssue> Errors,
    IReadOnlyList<ValidationIssue> Warnings);

public sealed record MergeRequest(
    IReadOnlyList<Guid> ReportIds,
    MergeStrategy Strategy = MergeStrategy.Combine,
    bool Dedupe = false,
    string? Name = null,
    string[]? Labels = null);

public sealed record MergePreview(
    SummaryDto Summary,
    string? RunId,
    string ToolName,
    IReadOnlyList<MergeConflict> Conflicts,
    IReadOnlyList<string> Warnings,
    MergeStats Stats);

public sealed record MergeOutcome(MergePreview Preview, ReportListItem? Report);

/// <summary>Problem raised by services for bad input (mapped to 400/404 by the API).</summary>
public sealed class ServiceException(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

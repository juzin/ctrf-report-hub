using System.Linq.Expressions;
using CtrfHub.Infrastructure.Data;

namespace CtrfHub.Infrastructure.Services;

internal static class Mapping
{
    public static readonly Expression<Func<Report, ReportListItem>> ToListItem = r => new ReportListItem(
        r.Id, r.Project!.Slug, r.ReportName, r.CtrfReportId, r.RunId, r.ToolName, r.ToolVersion,
        r.OccurredAt, r.UploadedAt,
        new SummaryDto(r.Tests, r.Passed, r.Failed, r.Skipped, r.Pending, r.Other, r.Flaky, r.Start, r.Stop, r.Duration),
        r.Branch, r.Commit, r.BuildName, r.BuildNumber, r.BuildUrl, r.TestEnvironment, r.Source, r.Labels,
        r.WarningCount, r.RunErrorCount);

    /// <summary>In-memory mapping for an entity that is already loaded (does not touch navigation properties).</summary>
    public static ReportListItem ListItem(Report r, string projectSlug) => new(
        r.Id, projectSlug, r.ReportName, r.CtrfReportId, r.RunId, r.ToolName, r.ToolVersion,
        r.OccurredAt, r.UploadedAt, SummaryDto.From(r),
        r.Branch, r.Commit, r.BuildName, r.BuildNumber, r.BuildUrl, r.TestEnvironment, r.Source, r.Labels,
        r.WarningCount, r.RunErrorCount);

    public static readonly Expression<Func<TestResultRow, TestListItem>> ToTestItem = t => new TestListItem(
        t.Id, t.Position, t.TestKey, t.TestId, t.Name, t.Suite, t.FilePath, t.Status, t.Duration, t.Flaky,
        t.Retries, t.Message, t.Tags, t.Browser);
}

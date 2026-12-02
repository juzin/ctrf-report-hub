using System.Text;
using System.Text.Json;
using CtrfHub.Core.Validation;
using CtrfHub.Infrastructure.Blobs;
using CtrfHub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CtrfHub.Infrastructure.Services;

public sealed record ReportFilter
{
    public string? Branch { get; init; }
    public string? Label { get; init; }
    public string? RunId { get; init; }
    public string? Tool { get; init; }
    public string? Environment { get; init; }
    public bool? HasFailures { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public ReportSource? Source { get; init; }

    /// <summary>Free text: report name, branch, commit or build name.</summary>
    public string? Search { get; init; }
}

public enum TestSort
{
    /// <summary>Failed first, then other, pending, skipped, passed; ties by position.</summary>
    Severity,
    Position,
    Name,
    Duration,
}

public sealed record TestFilter
{
    public IReadOnlyList<string>? Statuses { get; init; }
    public string? Search { get; init; }
    public string? Suite { get; init; }
    public string? Tag { get; init; }
    public bool? Flaky { get; init; }
    public TestSort Sort { get; init; } = TestSort.Severity;
    public bool Descending { get; init; }
}

public sealed class ReportQueryService(CtrfHubDbContext db, IBlobStore blobs)
{
    public const int MaxPageSize = 500;

    /// <summary>
    /// Lists reports newest first. Use <paramref name="cursor"/> (API) or <paramref name="skip"/> (UI paging);
    /// <paramref name="includeTotal"/> adds a count query.
    /// </summary>
    public async Task<Page<ReportListItem>> ListAsync(
        string projectSlug, ReportFilter filter, int take = 50, string? cursor = null, int skip = 0,
        bool includeTotal = false, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, MaxPageSize);
        var q = db.Reports.AsNoTracking().Where(r => r.Project!.Slug == projectSlug);

        if (!string.IsNullOrWhiteSpace(filter.Branch)) q = q.Where(r => r.Branch == filter.Branch);
        if (!string.IsNullOrWhiteSpace(filter.Label)) q = q.Where(r => r.Labels.Contains(filter.Label));
        if (!string.IsNullOrWhiteSpace(filter.RunId)) q = q.Where(r => r.RunId == filter.RunId);
        if (!string.IsNullOrWhiteSpace(filter.Tool)) q = q.Where(r => r.ToolName == filter.Tool);
        if (!string.IsNullOrWhiteSpace(filter.Environment)) q = q.Where(r => r.TestEnvironment == filter.Environment);
        if (filter.HasFailures is true) q = q.Where(r => r.Failed > 0);
        if (filter.HasFailures is false) q = q.Where(r => r.Failed == 0);
        if (filter.From is { } from) q = q.Where(r => r.OccurredAt >= from);
        if (filter.To is { } to) q = q.Where(r => r.OccurredAt <= to);
        if (filter.Source is { } source) q = q.Where(r => r.Source == source);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{EscapeLike(filter.Search.Trim())}%";
            q = q.Where(r => EF.Functions.ILike(r.ReportName ?? "", pattern) ||
                             EF.Functions.ILike(r.Branch ?? "", pattern) ||
                             EF.Functions.ILike(r.Commit ?? "", pattern) ||
                             EF.Functions.ILike(r.BuildName ?? "", pattern) ||
                             EF.Functions.ILike(r.FileName ?? "", pattern));
        }

        int? total = includeTotal ? await q.CountAsync(ct) : null;

        if (DecodeReportCursor(cursor) is var (at, id))
            q = q.Where(r => r.OccurredAt < at || (r.OccurredAt == at && r.Id.CompareTo(id) < 0));

        var items = await q.OrderByDescending(r => r.OccurredAt).ThenByDescending(r => r.Id)
            .Skip(cursor is null ? skip : 0)
            .Take(take + 1)
            .Select(Mapping.ToListItem)
            .ToListAsync(ct);

        string? next = null;
        if (items.Count > take)
        {
            items.RemoveAt(take);
            var last = items[^1];
            next = EncodeCursor($"{last.OccurredAt.UtcTicks}:{last.Id}");
        }

        return new Page<ReportListItem>(items, total, next);
    }

    public async Task<ReportDetail?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.Reports.AsNoTracking().Include(x => x.Project).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return null;

        var sources = await db.ReportLineage.Where(l => l.MergedReportId == id)
            .OrderBy(l => l.Position)
            .Join(db.Reports, l => l.SourceReportId, s => s.Id, (l, s) => new LineageItem(s.Id, s.ReportName ?? s.FileName, s.OccurredAt))
            .ToListAsync(ct);
        var mergedInto = await db.ReportLineage.Where(l => l.SourceReportId == id)
            .Join(db.Reports, l => l.MergedReportId, m => m.Id, (l, m) => new LineageItem(m.Id, m.ReportName ?? m.FileName, m.OccurredAt))
            .ToListAsync(ct);

        return new ReportDetail(
            Mapping.ListItem(r, r.Project!.Slug),
            r.SpecVersion,
            r.GeneratedBy,
            r.FileName,
            r.SizeBytes,
            r.Sha256,
            r.CreatedBy,
            ParseJson(r.Environment),
            ParseJson(r.RunErrors),
            r.Warnings is null ? [] : JsonSerializer.Deserialize<List<ValidationIssue>>(r.Warnings) ?? [],
            sources,
            mergedInto);
    }

    public async Task<Page<TestListItem>> ListTestsAsync(
        Guid reportId, TestFilter filter, int take = 100, string? cursor = null, int skip = 0,
        bool includeTotal = false, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, MaxPageSize);
        var q = db.TestResults.AsNoTracking().Where(t => t.ReportId == reportId);

        if (filter.Statuses is { Count: > 0 } statuses) q = q.Where(t => statuses.Contains(t.Status));
        if (filter.Flaky is { } flaky) q = q.Where(t => t.Flaky == flaky);
        if (!string.IsNullOrWhiteSpace(filter.Tag)) q = q.Where(t => t.Tags != null && t.Tags.Contains(filter.Tag));
        if (!string.IsNullOrWhiteSpace(filter.Suite)) q = q.Where(t => t.Suite != null && t.Suite.Contains(filter.Suite));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{EscapeLike(filter.Search.Trim())}%";
            q = q.Where(t => EF.Functions.ILike(t.Name, pattern) ||
                             EF.Functions.ILike(t.Message ?? "", pattern) ||
                             EF.Functions.ILike(t.FilePath ?? "", pattern));
        }

        int? total = includeTotal ? await q.CountAsync(ct) : null;

        // Cursor paging is offered for the stable position order; other sorts page by offset.
        var sort = filter.Sort;
        if (cursor is not null)
        {
            sort = TestSort.Position;
            if (int.TryParse(DecodeCursor(cursor), out var after)) q = q.Where(t => t.Position > after);
        }

        q = sort switch
        {
            TestSort.Position => filter.Descending && cursor is null ? q.OrderByDescending(t => t.Position) : q.OrderBy(t => t.Position),
            TestSort.Name => filter.Descending ? q.OrderByDescending(t => t.Name).ThenBy(t => t.Position) : q.OrderBy(t => t.Name).ThenBy(t => t.Position),
            TestSort.Duration => filter.Descending ? q.OrderByDescending(t => t.Duration).ThenBy(t => t.Position) : q.OrderBy(t => t.Duration).ThenBy(t => t.Position),
            _ => q.OrderBy(t => t.Status == "failed" ? 0 : t.Status == "other" ? 1 : t.Status == "pending" ? 2 : t.Status == "skipped" ? 3 : 4)
                  .ThenBy(t => t.Position),
        };

        var items = await q.Skip(cursor is null ? skip : 0).Take(take + 1).Select(Mapping.ToTestItem).ToListAsync(ct);
        string? next = null;
        if (items.Count > take)
        {
            items.RemoveAt(take);
            if (sort == TestSort.Position && !filter.Descending) next = EncodeCursor(items[^1].Position.ToString());
        }

        return new Page<TestListItem>(items, total, next);
    }

    public async Task<TestDetail?> GetTestAsync(Guid reportId, long testId, CancellationToken ct = default)
    {
        var row = await db.TestResults.AsNoTracking()
            .Where(t => t.ReportId == reportId && t.Id == testId)
            .Select(t => new { Item = new TestListItem(t.Id, t.Position, t.TestKey, t.TestId, t.Name, t.Suite, t.FilePath, t.Status, t.Duration, t.Flaky, t.Retries, t.Message, t.Tags, t.Browser), t.Details })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;
        using var doc = JsonDocument.Parse(row.Details);
        return new TestDetail(row.Item, reportId, doc.RootElement.Clone());
    }

    /// <summary>Opens the original document bytes, or null when the report does not exist.</summary>
    public async Task<(Stream Stream, string FileName)?> OpenOriginalAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.Reports.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.BlobKey, x.FileName, x.ReportName })
            .FirstOrDefaultAsync(ct);
        if (r is null) return null;
        var stream = await blobs.OpenReadAsync(r.BlobKey, ct);
        if (stream is null) return null;
        var name = r.FileName ?? $"ctrf-{id:N}.json";
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name += ".json";
        return (stream, name);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.Reports.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return false;
        db.Reports.Remove(r);
        await db.SaveChangesAsync(ct);
        await blobs.DeleteAsync(r.BlobKey, ct);
        return true;
    }

    public Task<List<string>> ListBranchesAsync(string projectSlug, CancellationToken ct = default) =>
        db.Reports.Where(r => r.Project!.Slug == projectSlug && r.Branch != null)
            .Select(r => r.Branch!).Distinct().OrderBy(b => b).Take(200).ToListAsync(ct);

    private static JsonElement? ParseJson(string? json)
    {
        if (json is null) return null;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string EncodeCursor(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return null;
        try
        {
            var s = cursor.Replace('-', '+').Replace('_', '/');
            s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
            return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }
        catch (FormatException)
        {
            throw new ServiceException("Invalid cursor.");
        }
    }

    private static (DateTimeOffset, Guid)? DecodeReportCursor(string? cursor)
    {
        var raw = DecodeCursor(cursor);
        if (raw is null) return null;
        var parts = raw.Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[0], out var ticks) || !Guid.TryParse(parts[1], out var id))
            throw new ServiceException("Invalid cursor.");
        return (new DateTimeOffset(ticks, TimeSpan.Zero), id);
    }
}

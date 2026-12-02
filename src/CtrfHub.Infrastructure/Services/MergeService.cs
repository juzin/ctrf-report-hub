using System.Security.Cryptography;
using CtrfHub.Core.Merge;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;
using CtrfHub.Infrastructure.Blobs;
using CtrfHub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CtrfHub.Infrastructure.Services;

/// <summary>Merges stored reports of one project into a new stored report (or only previews the result).</summary>
public sealed class MergeService(
    CtrfHubDbContext db,
    IBlobStore blobs,
    ProjectService projects,
    ReportIngestionService ingestion)
{
    public const int MaxInputs = 100;

    public async Task<MergeOutcome> MergeAsync(string projectSlug, MergeRequest request, bool store, CancellationToken ct = default)
    {
        var project = await projects.FindEntityAsync(projectSlug, ct)
                      ?? throw new ServiceException($"Project '{projectSlug}' not found.", 404);

        var ids = request.ReportIds.Distinct().ToList();
        if (ids.Count < 2) throw new ServiceException("Select at least two reports to merge.");
        if (ids.Count > MaxInputs) throw new ServiceException($"At most {MaxInputs} reports can be merged at once.");

        var rows = await db.Reports.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Select(r => new { r.Id, r.ProjectId, r.BlobKey })
            .ToListAsync(ct);
        var missing = ids.Except(rows.Select(r => r.Id)).ToList();
        if (missing.Count > 0) throw new ServiceException($"Report(s) not found: {string.Join(", ", missing)}", 404);
        if (rows.Any(r => r.ProjectId != project.Id))
            throw new ServiceException("All reports must belong to the same project.");

        var inputs = new List<MergeInput>(ids.Count);
        foreach (var id in ids)
        {
            var row = rows.First(r => r.Id == id);
            inputs.Add(new MergeInput(await LoadAsync(row.BlobKey, ct), id.ToString()));
        }

        var result = CtrfMerger.Merge(inputs, new MergeOptions
        {
            Strategy = request.Strategy,
            Dedupe = request.Dedupe,
            ReportName = request.Name,
        });

        var s = result.Report.Results.Summary;
        var preview = new MergePreview(
            new SummaryDto(s.Tests, s.Passed, s.Failed, s.Skipped, s.Pending, s.Other, s.Flaky ?? 0, s.Start, s.Stop, s.Duration ?? 0),
            result.Report.RunId,
            result.Report.Results.Tool.Name,
            result.Conflicts,
            result.Warnings,
            result.Stats);
        if (!store) return new MergeOutcome(preview, null);

        var bytes = CtrfJson.SerializeToUtf8(result.Report);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var report = await ingestion.StoreAsync(project, bytes, sha, result.Report, [], new IngestOptions
        {
            Source = ReportSource.Merge,
            Labels = request.Labels ?? [],
            FileName = $"merged-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json",
        }, ids, ct);

        return new MergeOutcome(preview, Mapping.ListItem(report, project.Slug));
    }

    private async Task<CtrfReport> LoadAsync(string blobKey, CancellationToken ct)
    {
        await using var stream = await blobs.OpenReadAsync(blobKey, ct)
                                 ?? throw new ServiceException($"Stored document {blobKey} is missing.", 500);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return CtrfJson.Deserialize(ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }
}

using System.Text.RegularExpressions;
using CtrfHub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CtrfHub.Infrastructure.Services;

public sealed partial class ProjectService(CtrfHubDbContext db, ICurrentUser user, Blobs.IBlobStore blobs)
{
    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,99}$")]
    private static partial Regex SlugPattern();

    public static bool IsValidSlug(string slug) => SlugPattern().IsMatch(slug);

    public async Task<IReadOnlyList<ProjectDto>> ListAsync(CancellationToken ct = default)
    {
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);
        var counts = await db.Reports.GroupBy(r => r.ProjectId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var result = new List<ProjectDto>(projects.Count);
        foreach (var p in projects)
        {
            var latest = await db.Reports.AsNoTracking()
                .Where(r => r.ProjectId == p.Id)
                .OrderByDescending(r => r.OccurredAt)
                .Select(Mapping.ToListItem)
                .FirstOrDefaultAsync(ct);
            result.Add(ToDto(p, counts.GetValueOrDefault(p.Id), latest));
        }

        return result;
    }

    public async Task<ProjectDto?> GetAsync(string slug, CancellationToken ct = default)
    {
        var p = await FindEntityAsync(slug, ct);
        if (p is null) return null;
        var count = await db.Reports.CountAsync(r => r.ProjectId == p.Id, ct);
        var latest = await db.Reports.AsNoTracking()
            .Where(r => r.ProjectId == p.Id)
            .OrderByDescending(r => r.OccurredAt)
            .Select(Mapping.ToListItem)
            .FirstOrDefaultAsync(ct);
        return ToDto(p, count, latest);
    }

    public async Task<ProjectDto> CreateAsync(string slug, string? name, bool strict = false, CancellationToken ct = default)
    {
        slug = slug.Trim().ToLowerInvariant();
        if (!IsValidSlug(slug))
            throw new ServiceException("Slug must be 1-100 characters: lowercase letters, digits, '.', '_' or '-', starting with a letter or digit.");
        if (await db.Projects.AnyAsync(p => p.Slug == slug, ct))
            throw new ServiceException($"Project '{slug}' already exists.", 409);

        var project = new Project
        {
            Slug = slug,
            Name = string.IsNullOrWhiteSpace(name) ? slug : name.Trim(),
            StrictValidation = strict,
            CreatedBy = user.Name,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return ToDto(project, 0, null);
    }

    public async Task<ProjectDto> UpdateAsync(string slug, string? name, bool? strict, int? retentionDays, CancellationToken ct = default)
    {
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Slug == slug, ct)
                ?? throw new ServiceException($"Project '{slug}' not found.", 404);
        if (!string.IsNullOrWhiteSpace(name)) p.Name = name.Trim();
        if (strict is not null) p.StrictValidation = strict.Value;
        if (retentionDays is not null) p.RetentionDays = retentionDays <= 0 ? null : retentionDays;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(slug, ct))!;
    }

    public async Task DeleteAsync(string slug, CancellationToken ct = default)
    {
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Slug == slug, ct)
                ?? throw new ServiceException($"Project '{slug}' not found.", 404);
        var keys = await db.Reports.Where(r => r.ProjectId == p.Id).Select(r => r.BlobKey).ToListAsync(ct);
        db.Projects.Remove(p);
        await db.SaveChangesAsync(ct);
        foreach (var key in keys) await blobs.DeleteAsync(key, ct);
    }

    internal Task<Project?> FindEntityAsync(string slug, CancellationToken ct) =>
        db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug.ToLowerInvariant(), ct);

    internal async Task<Project> GetOrCreateEntityAsync(string slug, CancellationToken ct)
    {
        var existing = await FindEntityAsync(slug, ct);
        if (existing is not null) return existing;
        try
        {
            await CreateAsync(slug, null, ct: ct);
        }
        catch (ServiceException ex) when (ex.StatusCode == 409)
        {
            // Created concurrently by another upload.
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
        }

        return (await FindEntityAsync(slug, ct))!;
    }

    private static ProjectDto ToDto(Project p, int count, ReportListItem? latest) =>
        new(p.Id, p.Slug, p.Name, p.StrictValidation, p.RetentionDays, p.CreatedAt, count, latest);
}

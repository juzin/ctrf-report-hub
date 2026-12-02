namespace CtrfHub.Infrastructure.Auth;

/// <summary>
/// Authorization policy names used by every API endpoint and Blazor page. Each policy requires a
/// <see cref="PermissionClaim"/> with the same value. Today the anonymous-admin handler grants all of
/// them; a real login only has to issue the right claims.
/// </summary>
public static class Policies
{
    public const string PermissionClaim = "permission";

    public const string ReportsRead = "reports.read";
    public const string ReportsWrite = "reports.write";
    public const string ReportsDelete = "reports.delete";
    public const string ProjectsAdmin = "projects.admin";

    public static readonly IReadOnlyList<string> All = [ReportsRead, ReportsWrite, ReportsDelete, ProjectsAdmin];
}

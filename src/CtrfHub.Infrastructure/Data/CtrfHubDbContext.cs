using Microsoft.EntityFrameworkCore;

namespace CtrfHub.Infrastructure.Data;

public sealed class CtrfHubDbContext(DbContextOptions<CtrfHubDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<TestResultRow> TestResults => Set<TestResultRow>();
    public DbSet<ReportLineage> ReportLineage => Set<ReportLineage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Project>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200);
        });

        b.Entity<ApiToken>(e =>
        {
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        b.Entity<Report>(e =>
        {
            e.HasOne(x => x.Project).WithMany(p => p.Reports).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Environment).HasColumnType("jsonb");
            e.Property(x => x.RunErrors).HasColumnType("jsonb");
            e.Property(x => x.Warnings).HasColumnType("jsonb");
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.ProjectId, x.OccurredAt }).IsDescending(false, true);
            e.HasIndex(x => new { x.ProjectId, x.RunId });
            e.HasIndex(x => new { x.ProjectId, x.Branch });
            e.HasIndex(x => new { x.ProjectId, x.Sha256 });
            e.HasIndex(x => x.Labels).HasMethod("gin");
        });

        b.Entity<TestResultRow>(e =>
        {
            e.ToTable("test_results");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasOne<Report>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Details).HasColumnType("jsonb");
            e.HasIndex(x => new { x.ReportId, x.Position });
            e.HasIndex(x => new { x.ReportId, x.Status });
            e.HasIndex(x => new { x.TestKey, x.ReportId });
        });

        b.Entity<ReportLineage>(e =>
        {
            e.ToTable("report_lineage");
            e.HasKey(x => new { x.MergedReportId, x.SourceReportId });
            e.HasOne<Report>().WithMany().HasForeignKey(x => x.MergedReportId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Report>().WithMany().HasForeignKey(x => x.SourceReportId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

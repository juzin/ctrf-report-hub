using CtrfHub.Infrastructure.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CtrfHub.Api;

internal sealed class DatabaseHealthCheck(CtrfHubDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database is not reachable.");
}

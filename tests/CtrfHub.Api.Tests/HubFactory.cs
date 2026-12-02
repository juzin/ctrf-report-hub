using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(CtrfHub.Api.Tests.HubFactory))]

namespace CtrfHub.Api.Tests;

/// <summary>Runs the real app against a throwaway PostgreSQL container (needs Docker).</summary>
public sealed class HubFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();
    private readonly string _blobs = Path.Combine(Path.GetTempPath(), "ctrfhub-tests-" + Guid.NewGuid().ToString("N"));

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DATABASE_URL", _postgres.GetConnectionString());
        builder.UseSetting("BLOB_PATH", _blobs);
        builder.UseEnvironment("Testing");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        if (Directory.Exists(_blobs)) Directory.Delete(_blobs, recursive: true);
    }
}

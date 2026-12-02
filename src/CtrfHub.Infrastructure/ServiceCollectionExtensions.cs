using CtrfHub.Infrastructure.Blobs;
using CtrfHub.Infrastructure.Data;
using CtrfHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CtrfHub.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers database, blob storage and application services.
    /// Connection string: <c>DATABASE_URL</c>, else <c>ConnectionStrings:Default</c>.
    /// Blob folder: <c>BLOB_PATH</c>, else <c>Storage:BlobPath</c>.
    /// </summary>
    public static IServiceCollection AddCtrfHubInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config["DATABASE_URL"] ?? config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Set DATABASE_URL or ConnectionStrings:Default.");
        connectionString = DatabaseSetup.NormalizeConnectionString(connectionString);

        services.AddDbContext<CtrfHubDbContext>(o => DatabaseSetup.Configure(o, connectionString));

        var blobStore = (config["BLOB_STORE"] ?? "fs").ToLowerInvariant();
        if (blobStore != "fs")
            throw new InvalidOperationException($"BLOB_STORE '{blobStore}' is not supported yet. Use 'fs'.");
        services.AddSingleton(new BlobStoreOptions { Path = config["BLOB_PATH"] ?? config["Storage:BlobPath"] ?? "data/blobs" });
        services.AddSingleton<IBlobStore, FileSystemBlobStore>();

        services.AddScoped<ProjectService>();
        services.AddScoped<ReportIngestionService>();
        services.AddScoped<ReportQueryService>();
        services.AddScoped<MergeService>();
        services.AddScoped<CurrentUserOverride>();
        return services;
    }

    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CtrfHubDbContext>();
        await db.Database.MigrateAsync(ct);
    }
}

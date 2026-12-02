using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CtrfHub.Infrastructure.Data;

/// <summary>Used only by <c>dotnet ef migrations add</c>.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CtrfHubDbContext>
{
    public CtrfHubDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CtrfHubDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=ctrfhub;Username=ctrfhub;Password=ctrfhub");
        return new CtrfHubDbContext(options.Options);
    }
}

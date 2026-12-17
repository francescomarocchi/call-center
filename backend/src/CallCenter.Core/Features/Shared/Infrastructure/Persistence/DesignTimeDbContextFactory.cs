using CallCenter.Core.Features.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CallCenter.Core.Features.Shared.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CallCenterDbContext>
{
    public CallCenterDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__MySql")
            ?? "server=localhost;port=3307;database=callcenter;user=callcenter;password=callcenter";

        var options = new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseMySql(
                connectionString,
                new MySqlServerVersion(new Version(AppDefaults.MySqlServerVersion)))
            .UseSnakeCaseNamingConvention()
            .Options;

        return new CallCenterDbContext(options);
    }
}

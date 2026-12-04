using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Car.Infrastructure.Persistence;

/// <summary>Used by `dotnet ef` only. Reads CARDB_CONNECTION, else the local LocalDB default (integrated auth, no secret).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CarDbContext>
{
    public CarDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("CARDB_CONNECTION")
                 ?? @"Server=(localdb)\MSSQLLocalDB;Database=CarInADay;Trusted_Connection=True;MultipleActiveResultSets=False";
        return new CarDbContext(new DbContextOptionsBuilder<CarDbContext>().UseSqlServer(cs).Options);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using OpenTicker.EntityFrameworkCore.DbContextFactory;

namespace JobPilot.Sample.OpenTicker;

/// <summary>Lets <c>dotnet ef migrations add ... --context OpenTickerDbContext</c> create OpenTicker's tables as migrations.</summary>
internal sealed class OpenTickerDesignTimeFactory : IDesignTimeDbContextFactory<OpenTickerDbContext>
{
    public OpenTickerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OpenTickerDbContext>()
            .UseSqlite("Data Source=openticker.db", sqlite => sqlite.MigrationsAssembly(typeof(OpenTickerDesignTimeFactory).Assembly.GetName().Name))
            .Options);
}

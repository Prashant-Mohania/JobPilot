using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TickerQ.EntityFrameworkCore.DbContextFactory;

namespace JobPilot.Sample.TickerQ;

/// <summary>Lets <c>dotnet ef migrations add ... --context TickerQDbContext</c> create TickerQ's tables as migrations.</summary>
internal sealed class TickerQDesignTimeFactory : IDesignTimeDbContextFactory<TickerQDbContext>
{
    public TickerQDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TickerQDbContext>()
            .UseSqlite("Data Source=tickerq.db", sqlite => sqlite.MigrationsAssembly(typeof(TickerQDesignTimeFactory).Assembly.GetName().Name))
            .Options);
}

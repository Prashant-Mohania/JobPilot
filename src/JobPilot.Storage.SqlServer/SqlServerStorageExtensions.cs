using JobPilot.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobPilot;

public static class SqlServerStorageExtensions
{
    /// <summary>Stores JobPilot's users, roles, job groups, API keys and preferences in SqlServer. Migrations are applied on startup.</summary>
    public static JobPilotBuilder UseSqlServerStorage(this JobPilotBuilder builder, string connectionString) =>
        builder.UseEntityFrameworkStorage(options => options.UseSqlServer(connectionString,
            db => db.MigrationsAssembly(typeof(SqlServerStorageExtensions).Assembly.GetName().Name)));
}

/// <summary>Used only by <c>dotnet ef migrations add</c>.</summary>
internal sealed class SqlServerDesignTimeFactory : IDesignTimeDbContextFactory<JobPilotDbContext>
{
    public JobPilotDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<JobPilotDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=JobPilotDesign;Trusted_Connection=True", db => db.MigrationsAssembly(typeof(SqlServerStorageExtensions).Assembly.GetName().Name))
            .Options;
        return new JobPilotDbContext(options);
    }
}

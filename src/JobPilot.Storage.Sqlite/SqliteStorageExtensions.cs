using JobPilot.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobPilot;

public static class SqliteStorageExtensions
{
    /// <summary>Stores JobPilot's users, roles, job groups, API keys and preferences in Sqlite. Migrations are applied on startup.</summary>
    public static JobPilotBuilder UseSqliteStorage(this JobPilotBuilder builder, string connectionString) =>
        builder.UseEntityFrameworkStorage(options => options.UseSqlite(connectionString,
            db => db.MigrationsAssembly(typeof(SqliteStorageExtensions).Assembly.GetName().Name)));
}

/// <summary>Used only by <c>dotnet ef migrations add</c>.</summary>
internal sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<JobPilotDbContext>
{
    public JobPilotDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<JobPilotDbContext>()
            .UseSqlite("Data Source=design-time.db", db => db.MigrationsAssembly(typeof(SqliteStorageExtensions).Assembly.GetName().Name))
            .Options;
        return new JobPilotDbContext(options);
    }
}

using JobPilot.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobPilot;

public static class PostgreSqlStorageExtensions
{
    /// <summary>Stores JobPilot's users, roles, job groups, API keys and preferences in PostgreSql. Migrations are applied on startup.</summary>
    public static JobPilotBuilder UsePostgreSqlStorage(this JobPilotBuilder builder, string connectionString) =>
        builder.UseEntityFrameworkStorage(options => options.UseNpgsql(connectionString,
            db => db.MigrationsAssembly(typeof(PostgreSqlStorageExtensions).Assembly.GetName().Name)));
}

/// <summary>Used only by <c>dotnet ef migrations add</c>.</summary>
internal sealed class PostgreSqlDesignTimeFactory : IDesignTimeDbContextFactory<JobPilotDbContext>
{
    public JobPilotDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<JobPilotDbContext>()
            .UseNpgsql("Host=localhost;Database=jobpilot_design;Username=postgres;Password=postgres", db => db.MigrationsAssembly(typeof(PostgreSqlStorageExtensions).Assembly.GetName().Name))
            .Options;
        return new JobPilotDbContext(options);
    }
}

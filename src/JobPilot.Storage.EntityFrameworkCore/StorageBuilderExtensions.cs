using JobPilot.Access;
using JobPilot.Providers;
using JobPilot.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JobPilot;

public static class StorageBuilderExtensions
{
    /// <summary>
    /// Uses Entity Framework Core for JobPilot's own data. Database packages (JobPilot.Storage.Sqlite and others)
    /// call this with their provider and migrations assembly; call it directly only for a custom setup.
    /// </summary>
    public static JobPilotBuilder UseEntityFrameworkStorage(this JobPilotBuilder builder, Action<DbContextOptionsBuilder> configure)
    {
        builder.Services.AddDbContext<JobPilotDbContext>(configure);
        builder.Services.TryAddScoped<IUserStore, EfUserStore>();
        builder.Services.TryAddScoped<IRoleStore, EfRoleStore>();
        builder.Services.TryAddScoped<IJobGroupStore, EfJobGroupStore>();
        builder.Services.TryAddScoped<IApiKeyStore, EfApiKeyStore>();
        builder.Services.TryAddScoped<IUserPreferenceStore, EfUserPreferenceStore>();
        builder.Services.TryAddSingleton<IRunHistoryStore, EfRunHistoryStore>();
        builder.Services.TryAddScoped<IJobPilotStorageInitializer, EfStorageInitializer>();
        return builder;
    }
}

using JobPilot.Access;
using JobPilot.Hosting;
using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JobPilot;

/// <summary>Returned by <c>AddJobPilot</c>. Storage and provider packages add extension methods to it.</summary>
public sealed class JobPilotBuilder
{
    public JobPilotBuilder(IServiceCollection services)
    {
        Services = services;
    }

    public IServiceCollection Services { get; }
}

public static class JobPilotCoreServiceCollectionExtensions
{
    /// <summary>Registers JobPilot's core services. Hosts call <c>AddJobPilot</c> from JobPilot.Web instead.</summary>
    public static JobPilotBuilder AddJobPilotCore(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddHttpClient(RemoteEndpointPasswordValidator.HttpClientName);
        services.AddLogging();
        services.AddOptions<JobPilotOptions>();

        services.TryAddSingleton<IJobProviderRegistry, JobProviderRegistry>();
        services.TryAddSingleton<IAccessResolver, AccessResolver>();
        services.TryAddSingleton<FunctionGroupIndex>();
        services.TryAddSingleton<JobPilotAuthorizer>();
        services.TryAddSingleton<SetupTokenProvider>();
        services.TryAddSingleton<IPasswordHasher<JobPilotUser>, PasswordHasher<JobPilotUser>>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExternalPasswordValidator, RemoteEndpointPasswordValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExternalPasswordValidator, LdapPasswordValidator>());

        services.TryAddScoped<JobService>();
        services.TryAddScoped<AccountService>();
        services.TryAddScoped<AccessAdminService>();
        services.TryAddScoped<PreferenceService>();

        services.TryAddSingleton<JobChangeMonitor>();
        services.AddHostedService<JobPilotStartup>();
        services.AddHostedService(sp => sp.GetRequiredService<JobChangeMonitor>());
        services.AddHostedService<RunHistoryCleanup>();
        return new JobPilotBuilder(services);
    }
}

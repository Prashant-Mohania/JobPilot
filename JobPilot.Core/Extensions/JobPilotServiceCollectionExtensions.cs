using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using JobPilot.Core.Configuration;
using JobPilot.Core.Managers;

namespace JobPilot.Core.Extensions;

public static class JobPilotServiceCollectionExtensions
{
    public static IServiceCollection AddJobPilot(this IServiceCollection services, JobPilotOptions options)
    {
        services.AddSingleton<JobPilotOptions>(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<JobPilotOptions>>().Value);
        services.TryAddScoped<IJobProviderManager, DefaultJobProviderManager>();
        return services;
    }

    public static IServiceCollection AddJobPilot(this IServiceCollection services, Action<JobPilotOptions>? configure = null)
    {
        var options = new JobPilotOptions();
        configure?.Invoke(options);
        return services.AddJobPilot(options);
    }
}

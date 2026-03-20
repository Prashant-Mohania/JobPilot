using JobPilot.Core.Configuration;
using JobPilot.Core.Extensions;
using JobPilot.TickerQ.Extensions;
using JobPilot.Web.Components;
using JobPilot.Web.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TickerQ.Utilities.Entities;

namespace JobPilot.Web.Extensions;

public static class JobPilotHostExtensions
{
    public static IServiceCollection AddJobPilotDashboard(this IServiceCollection services, IConfiguration configuration, string sectionName = "JobPilot")
    {
        var options = new JobPilotOptions();
        configuration.GetSection(sectionName).Bind(options);
        services.Configure<JobPilotOptions>(configuration.GetSection(sectionName));
        return services.AddJobPilotDashboard(options);
    }

    public static IServiceCollection AddJobPilotDashboard(this IServiceCollection services, JobPilotOptions options)
    {
        services.AddJobPilot(options);
        services.AddJobPilotWeb(options);
        return services;
    }

    public static IServiceCollection AddJobPilotDashboard(this IServiceCollection services, Action<JobPilotOptions>? configure = null)
    {
        var options = new JobPilotOptions();
        configure?.Invoke(options);
        return services.AddJobPilotDashboard(options);
    }

    public static IServiceCollection AddJobPilotTickerQDashboard(this IServiceCollection services, IConfiguration configuration, string sectionName = "JobPilot")
    {
        var options = new JobPilotOptions();
        configuration.GetSection(sectionName).Bind(options);
        services.Configure<JobPilotOptions>(configuration.GetSection(sectionName));
        return services.AddJobPilotTickerQDashboard(options);
    }

    public static IServiceCollection AddJobPilotTickerQDashboard(this IServiceCollection services, JobPilotOptions options)
    {
        return services.AddJobPilotTickerQDashboard<TimeTickerEntity, CronTickerEntity>(options);
    }

    public static IServiceCollection AddJobPilotTickerQDashboard(this IServiceCollection services, Action<JobPilotOptions>? configure = null)
    {
        var options = new JobPilotOptions();
        configure?.Invoke(options);
        return services.AddJobPilotTickerQDashboard(options);
    }

    public static IServiceCollection AddJobPilotTickerQDashboard<TTime, TCron>(this IServiceCollection services, JobPilotOptions options)
        where TTime : TimeTickerEntity<TTime>, new()
        where TCron : CronTickerEntity, new()
    {
        services.AddJobPilotDashboard(options);
        services.AddJobPilotTickerQ<TTime, TCron>();
        return services;
    }

    public static IServiceCollection AddJobPilotTickerQDashboard<TTime, TCron>(this IServiceCollection services, Action<JobPilotOptions>? configure = null)
        where TTime : TimeTickerEntity<TTime>, new()
        where TCron : CronTickerEntity, new()
    {
        var options = new JobPilotOptions();
        configure?.Invoke(options);
        return services.AddJobPilotTickerQDashboard<TTime, TCron>(options);
    }

    public static IEndpointRouteBuilder MapJobPilot(this IEndpointRouteBuilder endpoints, string apiPrefix = "/api/jobpilot")
    {
        var options = endpoints.ServiceProvider.GetRequiredService<JobPilotOptions>();

        endpoints.MapJobPilotEndpoints();
        endpoints.MapJobPilotApi(apiPrefix);
        endpoints.MapGroup(options.RoutePath.TrimEnd('/'))
            .MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        return endpoints;
    }
}

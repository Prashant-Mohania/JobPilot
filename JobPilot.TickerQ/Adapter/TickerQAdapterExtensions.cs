using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using JobPilot.Abstractions.Providers;
using JobPilot.TickerQ.Adapter;
using TickerQ.Utilities.Entities;

namespace JobPilot.TickerQ.Extensions;

public static class TickerQAdapterExtensions
{
    public static IServiceCollection AddJobPilotTickerQ(this IServiceCollection services)
    {
        return services.AddJobPilotTickerQ<TimeTickerEntity, CronTickerEntity>();
    }

    public static IServiceCollection AddJobPilotTickerQ<TTime, TCron>(this IServiceCollection services)
        where TTime : TimeTickerEntity<TTime>, new()
        where TCron : CronTickerEntity, new()
    {
        services.AddScoped<IJobProvider, TickerQJobProvider<TTime, TCron>>();
        return services;
    }
}

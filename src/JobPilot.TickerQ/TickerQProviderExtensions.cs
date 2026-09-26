using JobPilot.Providers;
using JobPilot.TickerQ;
using Microsoft.Extensions.DependencyInjection;
using TickerQ.Utilities.Entities;

namespace JobPilot;

public static class TickerQProviderExtensions
{
    /// <summary>
    /// Lets JobPilot manage TickerQ. Configure TickerQ itself as usual with <c>services.AddTickerQ(...)</c>
    /// and <c>app.UseTickerQ()</c>; JobPilot only reads and changes jobs through TickerQ's own APIs.
    /// </summary>
    public static JobPilotBuilder AddTickerQProvider(this JobPilotBuilder builder) =>
        builder.AddTickerQProvider<TimeTickerEntity, CronTickerEntity>();

    /// <summary>For hosts that use custom TickerQ entity types.</summary>
    public static JobPilotBuilder AddTickerQProvider<TTime, TCron>(this JobPilotBuilder builder)
        where TTime : TimeTickerEntity<TTime>, new()
        where TCron : CronTickerEntity, new()
    {
        builder.Services.AddSingleton<IJobProvider, TickerQJobProvider<TTime, TCron>>();
        return builder;
    }
}

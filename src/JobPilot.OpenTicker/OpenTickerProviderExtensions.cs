using JobPilot.Providers;
using JobPilot.OpenTicker;
using Microsoft.Extensions.DependencyInjection;
using OpenTicker.Utilities.Entities;

namespace JobPilot;

public static class OpenTickerProviderExtensions
{
    /// <summary>
    /// Lets JobPilot manage OpenTicker. Configure OpenTicker itself as usual with <c>services.AddOpenTicker(...)</c>
    /// and <c>app.UseOpenTicker()</c>; JobPilot only reads and changes jobs through OpenTicker's own APIs.
    /// </summary>
    public static JobPilotBuilder AddOpenTickerProvider(this JobPilotBuilder builder) =>
        builder.AddOpenTickerProvider<TimeTickerEntity, CronTickerEntity>();

    /// <summary>For hosts that use custom OpenTicker entity types.</summary>
    public static JobPilotBuilder AddOpenTickerProvider<TTime, TCron>(this JobPilotBuilder builder)
        where TTime : TimeTickerEntity<TTime>, new()
        where TCron : CronTickerEntity, new()
    {
        builder.Services.AddSingleton<IJobProvider, OpenTickerJobProvider<TTime, TCron>>();
        return builder;
    }
}

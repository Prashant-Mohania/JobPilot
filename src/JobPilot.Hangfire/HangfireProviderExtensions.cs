using JobPilot.Hangfire;
using JobPilot.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot;

/// <summary>Settings for the Hangfire provider.</summary>
public sealed class HangfireProviderOptions
{
    /// <summary>Time zone for schedules created in JobPilot. Schedules defined in code keep their own.</summary>
    public TimeZoneInfo ScheduleTimeZone { get; set; } = TimeZoneInfo.Utc;

    /// <summary>
    /// How many of the newest jobs in each state JobPilot reads when it lists, filters or counts jobs.
    /// Hangfire can't filter in its storage, so a higher number sees further back but makes pages slower.
    /// </summary>
    public int MaxJobsPerState { get; set; } = 1000;
}

public static class HangfireProviderExtensions
{
    /// <summary>
    /// Lets JobPilot manage Hangfire. Configure Hangfire itself as usual with <c>services.AddHangfire(...)</c> and
    /// <c>services.AddHangfireServer()</c>. JobPilot reads and changes jobs through Hangfire's own APIs and storage.
    /// </summary>
    public static JobPilotBuilder AddHangfireProvider(this JobPilotBuilder builder, Action<HangfireProviderOptions>? configure = null)
    {
        var options = new HangfireProviderOptions();
        configure?.Invoke(options);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<HangfireJobProvider>();
        builder.Services.AddSingleton<IJobProvider>(sp => sp.GetRequiredService<HangfireJobProvider>());
        builder.Services.AddHostedService<HangfireChangeFilter>();
        return builder;
    }
}

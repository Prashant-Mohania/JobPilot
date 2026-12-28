using JobPilot.Providers;
using JobPilot.Quartz;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot;

/// <summary>Settings for the Quartz.NET provider.</summary>
public sealed class QuartzProviderOptions
{
    /// <summary>The scheduler to manage, when the host runs more than one. Null means the default scheduler.</summary>
    public string? SchedulerName { get; set; }

    /// <summary>Time zone for schedules created in JobPilot. Schedules defined in code keep their own.</summary>
    public TimeZoneInfo ScheduleTimeZone { get; set; } = TimeZoneInfo.Utc;
}

public static class QuartzProviderExtensions
{
    /// <summary>
    /// Lets JobPilot manage Quartz.NET. Configure Quartz itself as usual with <c>services.AddQuartz(...)</c> and
    /// <c>services.AddQuartzHostedService()</c>. Quartz keeps no run history, so JobPilot records runs in its own storage.
    /// </summary>
    public static JobPilotBuilder AddQuartzProvider(this JobPilotBuilder builder, Action<QuartzProviderOptions>? configure = null)
    {
        var options = new QuartzProviderOptions();
        configure?.Invoke(options);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<QuartzJobProvider>();
        builder.Services.AddSingleton<IJobProvider>(sp => sp.GetRequiredService<QuartzJobProvider>());
        builder.Services.AddHostedService<QuartzRunRecorder>();
        return builder;
    }
}

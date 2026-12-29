using JobPilot.Providers;
using Microsoft.Extensions.Logging;
using Quartz;
using Quartz.Listener;

namespace JobPilot.Quartz;

/// <summary>Reports schedule changes on this node. <see cref="QuartzRunRecorder"/> reports the runs.</summary>
internal sealed class QuartzChangeListener : SchedulerListenerSupport
{
    private readonly QuartzJobProvider _provider;
    private readonly ILogger _logger;

    public QuartzChangeListener(QuartzJobProvider provider, ILogger logger)
    {
        _provider = provider;
        _logger = logger;
    }

    public override Task JobAdded(IJobDetail jobDetail, CancellationToken cancellationToken = default)
    {
        _provider.Remember(jobDetail);
        return Task.CompletedTask;
    }

    public override Task JobScheduled(ITrigger trigger, CancellationToken cancellationToken = default) =>
        GuardAsync(() => _provider.ReportAddedAsync(trigger));

    public override Task TriggerPaused(TriggerKey triggerKey, CancellationToken cancellationToken = default) => PlannedAsync(triggerKey);

    public override Task TriggerResumed(TriggerKey triggerKey, CancellationToken cancellationToken = default) => PlannedAsync(triggerKey);

    public override Task JobUnscheduled(TriggerKey triggerKey, CancellationToken cancellationToken = default)
    {
        _provider.ReportPlannedGone(triggerKey);
        return Task.CompletedTask;
    }

    public override Task TriggerFinalized(ITrigger trigger, CancellationToken cancellationToken = default)
    {
        // A one-time job's trigger ends when the job starts, and its run is reported then.
        if (QuartzMapping.IsRecurring(trigger))
        {
            _provider.ReportPlannedGone(trigger.Key);
        }

        return Task.CompletedTask;
    }

    // Whole groups and jobs are paused and resumed without naming their triggers.
    public override Task TriggersPaused(string? triggerGroup, CancellationToken cancellationToken = default) => AllRecurringAsync();
    public override Task TriggersResumed(string? triggerGroup, CancellationToken cancellationToken = default) => AllRecurringAsync();
    public override Task JobPaused(JobKey jobKey, CancellationToken cancellationToken = default) => AllRecurringAsync();
    public override Task JobsPaused(string jobGroup, CancellationToken cancellationToken = default) => AllRecurringAsync();
    public override Task JobResumed(JobKey jobKey, CancellationToken cancellationToken = default) => AllRecurringAsync();
    public override Task JobsResumed(string jobGroup, CancellationToken cancellationToken = default) => AllRecurringAsync();

    public override Task SchedulerStarted(CancellationToken cancellationToken = default) => HostAsync();
    public override Task SchedulerInStandbyMode(CancellationToken cancellationToken = default) => HostAsync();

    private Task PlannedAsync(TriggerKey key) => GuardAsync(() => _provider.ReportPlannedAsync(key));

    private Task AllRecurringAsync() => GuardAsync(_provider.ReportAllRecurringAsync);

    private Task HostAsync() => GuardAsync(async () =>
        _provider.ReportChange(new JobChange { Host = await _provider.GetStatusAsync(CancellationToken.None) }));

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Showing a Quartz.NET schedule change on open dashboards failed. They show it after a reload.");
        }
    }
}

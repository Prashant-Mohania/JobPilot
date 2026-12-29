using JobPilot.Providers;
using Quartz;
using Quartz.Listener;

namespace JobPilot.Quartz;

/// <summary>Reports schedule changes on this node. <see cref="QuartzRunRecorder"/> reports the runs.</summary>
internal sealed class QuartzChangeListener : SchedulerListenerSupport
{
    private readonly QuartzJobProvider _provider;

    public QuartzChangeListener(QuartzJobProvider provider)
    {
        _provider = provider;
    }

    public override Task JobScheduled(ITrigger trigger, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobUnscheduled(TriggerKey triggerKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task TriggerFinalized(ITrigger trigger, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task TriggerPaused(TriggerKey triggerKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task TriggersPaused(string? triggerGroup, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task TriggerResumed(TriggerKey triggerKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task TriggersResumed(string? triggerGroup, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobDeleted(JobKey jobKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobPaused(JobKey jobKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobsPaused(string jobGroup, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobResumed(JobKey jobKey, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task JobsResumed(string jobGroup, CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task SchedulingDataCleared(CancellationToken cancellationToken = default) => PlannedAsync();
    public override Task SchedulerStarted(CancellationToken cancellationToken = default) => HostAsync();
    public override Task SchedulerInStandbyMode(CancellationToken cancellationToken = default) => HostAsync();

    private Task PlannedAsync() => ReportAsync(JobChangeKinds.Jobs | JobChangeKinds.Recurring);

    private Task HostAsync() => ReportAsync(JobChangeKinds.Host);

    private Task ReportAsync(JobChangeKinds kinds)
    {
        _provider.ReportChange(kinds);
        return Task.CompletedTask;
    }
}

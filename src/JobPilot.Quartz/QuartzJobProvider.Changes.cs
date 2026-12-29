using System.Collections.Concurrent;
using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal sealed partial class QuartzJobProvider
{
    private const int MaxRememberedJobs = 5_000;

    private readonly ConcurrentDictionary<JobKey, (string Function, string? Description)> _jobsInCode = new();

    /// <summary>One-time triggers added in code on this node. Quartz can start a job before it says that it was scheduled.</summary>
    private readonly Dictionary<TriggerKey, PlannedState> _plannedInCode = new();

    private static readonly TimeSpan LateAnnouncement = TimeSpan.FromSeconds(1);

    private enum PlannedState
    {
        /// <summary>Open pages were told about it.</summary>
        Shown,

        /// <summary>Quartz announced it, but it had already started, so open pages weren't told.</summary>
        NotShown,

        /// <summary>It started, and Quartz hasn't announced it.</summary>
        Started
    }

    /// <summary>Remembers what a job runs, so scheduling it needs no look at the scheduler's storage.</summary>
    public void Remember(IJobDetail job)
    {
        if (_jobsInCode.Count >= MaxRememberedJobs)
        {
            _jobsInCode.Clear();
        }

        _jobsInCode[job.Key] = (FunctionNameOf(job), job.Description);
    }

    /// <summary>Reports a one-time job or schedule that application code or JobPilot added.</summary>
    public Task ReportAddedAsync(ITrigger trigger)
    {
        if (trigger.Key.Group is QuartzMapping.RunNowGroup or QuartzMapping.OneTimeGroup)
        {
            return Task.CompletedTask; // reported by ScheduleOneTimeAsync, or when it runs
        }

        if (!QuartzMapping.IsRecurring(trigger) && _jobsInCode.TryGetValue(trigger.JobKey, out var job))
        {
            ShowPlanned(trigger.Key, () => ReportScheduled(trigger, job.Function, job.Description)); // at once: it may start any moment
            return Task.CompletedTask;
        }

        return ReportPlannedAsync(trigger.Key, isNew: true);
    }

    private void ReportScheduled(ITrigger trigger, string function, string? jobDescription) => ReportChange(new JobChange
    {
        Job = JobChange.RemovedJob(trigger.Key.Group == QuartzMapping.OneTimeGroup ? trigger.Key.Name : QuartzMapping.ToId(trigger.Key)) with
        {
            Function = function,
            Description = Blank(trigger.Description) ?? jobDescription,
            ScheduledFor = trigger.GetNextFireTimeUtc() ?? trigger.StartTimeUtc,
            MaxAttempts = 1
        },
        InJobList = true,
        IsNew = true
    });

    /// <summary>Reports a job or schedule as it is now. This reads the scheduler once per schedule change, never per page.</summary>
    public async Task ReportPlannedAsync(TriggerKey key, bool isNew = false)
    {
        if (key.Group == QuartzMapping.RunNowGroup || await FindAsync(key, CancellationToken.None) is not { } planned || IsOver(planned))
        {
            if (isNew)
            {
                ShowPlanned(key, null);
            }

            return;
        }

        if (QuartzMapping.IsRecurring(planned.Trigger))
        {
            ReportChange(new JobChange { Recurring = ToRecurringSummary(planned, Array.Empty<RunRecord>()) });
        }
        else if (IsWaiting(planned))
        {
            void Report() => ReportChange(new JobChange { Job = ToSummary(planned), InJobList = true, IsNew = isNew, PreviousStatus = isNew ? null : JobStatus.Scheduled });
            if (isNew)
            {
                ShowPlanned(key, Report);
            }
            else
            {
                Report();
            }
        }
        else if (isNew)
        {
            ShowPlanned(key, null);
        }
    }

    /// <summary>Tells open pages about a one-time job added in code, unless it started in the meantime.</summary>
    private void ShowPlanned(TriggerKey key, Action? report)
    {
        lock (_plannedInCode)
        {
            if (_plannedInCode.TryGetValue(key, out var state) && state == PlannedState.Started)
            {
                _plannedInCode.Remove(key);
                return;
            }

            if (_plannedInCode.Count >= MaxRememberedJobs)
            {
                _plannedInCode.Clear();
            }

            _plannedInCode[key] = report is null ? PlannedState.NotShown : PlannedState.Shown;
            report?.Invoke();
        }
    }

    /// <summary>A one-time job added in code started. Its run is reported under an id of its own, so the planned job goes.</summary>
    public void ReportPlannedStarted(TriggerKey key, string function)
    {
        lock (_plannedInCode)
        {
            if (_plannedInCode.Remove(key, out var state))
            {
                if (state == PlannedState.Shown)
                {
                    ReportPlannedGone(key, function, JobStatus.Scheduled);
                }

                return;
            }

            _plannedInCode[key] = PlannedState.Started;
        }

        // Either Quartz is about to announce it, and then pages need neither message, or it was added on another node or
        // before a restart, and pages may show it. The job doesn't wait for this.
        _ = Task.Delay(LateAnnouncement).ContinueWith(_ =>
        {
            lock (_plannedInCode)
            {
                if (_plannedInCode.TryGetValue(key, out var state) && state == PlannedState.Started)
                {
                    _plannedInCode.Remove(key);
                    ReportPlannedGone(key, function, JobStatus.Scheduled);
                }
            }
        }, TaskScheduler.Default);
    }

    public async Task ReportAllRecurringAsync()
    {
        foreach (var planned in await GetPlannedAsync(recurring: true, null, CancellationToken.None))
        {
            ReportChange(new JobChange { Recurring = ToRecurringSummary(planned, Array.Empty<RunRecord>()) });
        }
    }

    public void ReportUnscheduled(TriggerKey key)
    {
        lock (_plannedInCode)
        {
            _plannedInCode.Remove(key);
        }

        ReportPlannedGone(key);
    }

    /// <summary>Reports that a trigger is gone. Quartz doesn't say which kind of job it was for.</summary>
    public void ReportPlannedGone(TriggerKey key, string function = "", JobStatus? previous = null)
    {
        if (key.Group == QuartzMapping.RunNowGroup)
        {
            return;
        }

        if (key.Group != QuartzMapping.RecurringGroup)
        {
            var id = key.Group == QuartzMapping.OneTimeGroup ? key.Name : QuartzMapping.ToId(key);
            ReportChange(new JobChange
            {
                Job = JobChange.RemovedJob(id) with { Function = function }, InJobList = true, Removed = true,
                PreviousStatus = key.Group == QuartzMapping.OneTimeGroup ? JobStatus.Scheduled : previous
            });
        }

        if (key.Group != QuartzMapping.OneTimeGroup && previous is null)
        {
            ReportChange(new JobChange { Recurring = JobChange.RemovedRecurring(QuartzMapping.ToId(key)), Removed = true });
        }
    }
}

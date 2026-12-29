using System.Collections.Concurrent;
using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal sealed partial class QuartzJobProvider
{
    private const int MaxRememberedJobs = 5_000;

    private readonly ConcurrentDictionary<JobKey, (string Function, string? Description)> _jobsInCode = new();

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
            ReportScheduled(trigger, job.Function, job.Description); // at once: it may start any moment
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
            return;
        }

        if (QuartzMapping.IsRecurring(planned.Trigger))
        {
            ReportChange(new JobChange { Recurring = ToRecurringSummary(planned, Array.Empty<RunRecord>()) });
        }
        else if (IsWaiting(planned))
        {
            ReportChange(new JobChange { Job = ToSummary(planned), InJobList = true, IsNew = isNew, PreviousStatus = isNew ? null : JobStatus.Scheduled });
        }
    }

    public async Task ReportAllRecurringAsync()
    {
        foreach (var planned in await GetPlannedAsync(recurring: true, null, CancellationToken.None))
        {
            ReportChange(new JobChange { Recurring = ToRecurringSummary(planned, Array.Empty<RunRecord>()) });
        }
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

using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quartz;

namespace JobPilot.Quartz;

/// <summary>
/// Writes every Quartz run on this node to JobPilot's run history and reports it to open dashboards. It attaches before the scheduler starts, and never lets
/// a storage problem reach the job.
/// </summary>
internal sealed class QuartzRunRecorder : IHostedService, IJobListener
{
    private const string RunKey = "jobpilot.run-record";

    private readonly QuartzJobProvider _provider;
    private readonly IRunHistoryStore _history;
    private readonly ILogger<QuartzRunRecorder> _logger;

    public QuartzRunRecorder(QuartzJobProvider provider, IRunHistoryStore history, ILogger<QuartzRunRecorder> logger)
    {
        _provider = provider;
        _history = history;
        _logger = logger;
    }

    public string Name => "JobPilot run history";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduler = await _provider.GetSchedulerAsync(cancellationToken);
        await _history.FailInterruptedAsync(QuartzJobProvider.Key, await _provider.GetWorkerNameAsync(cancellationToken),
            "The app stopped while this job was running.", cancellationToken);
        scheduler.ListenerManager.AddJobListener(this);
        scheduler.ListenerManager.AddSchedulerListener(new QuartzChangeListener(_provider, _logger));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default) => GuardAsync(async () =>
    {
        // Quartz calls this again with the same context when a job asks to be refired after an error.
        JobStatus? previous = JobStatus.Running;
        if (context.Get(RunKey) is not RunRecord run)
        {
            var key = context.Trigger.Key;
            string? recurringId = null;
            if (key.Group == QuartzMapping.RunNowGroup)
            {
                recurringId = context.Trigger.JobDataMap.GetString(QuartzMapping.RecurringIdKey);
            }
            else if (QuartzMapping.IsRecurring(context.Trigger))
            {
                recurringId = QuartzMapping.ToId(key);
            }

            run = new RunRecord
            {
                Id = key.Group is QuartzMapping.OneTimeGroup or QuartzMapping.RunNowGroup ? key.Name : Guid.NewGuid().ToString(),
                Provider = QuartzJobProvider.Key,
                RecurringJobId = recurringId,
                Function = _provider.FunctionNameOf(context.JobDetail),
                Description = context.Trigger.Description ?? context.JobDetail.Description,
                ScheduledFor = context.ScheduledFireTimeUtc ?? context.FireTimeUtc,
                StartedAt = context.FireTimeUtc,
                ArgumentsJson = QuartzMapping.ToArgumentsJson(context.MergedJobDataMap),
                Worker = await _provider.GetWorkerNameAsync(CancellationToken.None),
                ExecutionId = context.FireInstanceId
            };
            context.Put(RunKey, run);

            // Jobs scheduled in JobPilot keep their id when they start. Those scheduled in code get a new one.
            previous = key.Group == QuartzMapping.OneTimeGroup ? JobStatus.Scheduled : null;
            if (previous is null && recurringId is null)
            {
                _provider.ReportPlannedGone(key, run.Function, JobStatus.Scheduled);
            }
        }

        run.Status = JobStatus.Running;
        run.Attempts = context.RefireCount + 1;
        await _history.SaveAsync(run, CancellationToken.None);
        ReportChange(run, previous, context);
    });

    public Task JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default) => FinishAsync(context, JobStatus.Skipped, null);

    public Task JobWasExecuted(IJobExecutionContext context, JobExecutionException? jobException, CancellationToken cancellationToken = default)
    {
        // Quartz reports a job that ended with OperationCanceledException after an interrupt as finished without an error.
        var interrupted = context.CancellationToken.IsCancellationRequested;
        if (jobException is null)
        {
            return FinishAsync(context, interrupted ? JobStatus.Cancelled : JobStatus.Succeeded, null);
        }

        // Quartz wraps whatever the job threw.
        Exception error = jobException;
        while (error is SchedulerException && error.InnerException is { } inner)
        {
            error = inner;
        }

        return FinishAsync(context, interrupted && error is OperationCanceledException ? JobStatus.Cancelled : JobStatus.Failed, error);
    }

    private Task FinishAsync(IJobExecutionContext context, JobStatus status, Exception? error) => GuardAsync(async () =>
    {
        if (context.Get(RunKey) is not RunRecord run)
        {
            return;
        }

        run.Status = status;
        run.FinishedAt = DateTimeOffset.UtcNow;
        run.DurationMs = (long)context.JobRunTime.TotalMilliseconds;
        run.Error = status == JobStatus.Failed ? error?.Message : null;
        run.ErrorStackTrace = status == JobStatus.Failed ? error?.ToString() : null;
        await _history.SaveAsync(run, CancellationToken.None);
        ReportChange(run, JobStatus.Running, context);
    });

    private void ReportChange(RunRecord run, JobStatus? previous, IJobExecutionContext context) => _provider.ReportChange(new JobChange
    {
        Job = QuartzMapping.ToSummary(run),
        InJobList = run.RecurringJobId is null,
        IsNew = previous is null,
        PreviousStatus = previous,
        NextRunAt = run.RecurringJobId is not null && QuartzMapping.IsRecurring(context.Trigger) ? context.NextFireTimeUtc : null
    });

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Recording a Quartz.NET run in JobPilot failed. The job itself is not affected.");
        }
    }
}

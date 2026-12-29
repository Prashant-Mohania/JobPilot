using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.Extensions.Caching.Memory;

namespace JobPilot.Hangfire;

internal sealed partial class HangfireJobProvider
{
    private const string RetryCountParameter = "RetryCount";

    /// <summary>
    /// Reports a job's new state from what Hangfire passes along. Hangfire stores one-time jobs and the runs of recurring jobs the
    /// same way, and lists both.
    /// </summary>
    public void ReportChange(ApplyStateContext context)
    {
        if (!ReferenceEquals(context.Storage, _storage) || Changed is not { } changed)
        {
            return;
        }

        var (id, job, now) = (context.BackgroundJob.Id, context.BackgroundJob.Job, DateTimeOffset.UtcNow);
        var status = ToStatus(context.NewState.Name);
        var finished = status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled;
        var startedKey = $"jobpilot:hangfire:started:{id}";

        DateTimeOffset? started = null;
        if (status == JobStatus.Running)
        {
            started = _cache.Set(startedKey, now, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromDays(1) });
        }
        else if (finished && _cache.TryGetValue(startedKey, out DateTimeOffset at))
        {
            started = at;
            _cache.Remove(startedKey);
        }

        TimeSpan? duration = context.NewState is SucceededState succeeded ? TimeSpan.FromMilliseconds(succeeded.PerformanceDuration)
            : started is not null ? now - started
            : null;
        var retries = Parameter<int>(context, RetryCountParameter);
        var attempts = status is JobStatus.Queued or JobStatus.Scheduled ? retries : retries + 1;
        var recurringId = Parameter<string>(context, RecurringJobIdParameter);

        changed(new JobChange
        {
            Job = new JobSummary(
                id,
                FunctionNameOf(job, null),
                Parameter<string>(context, DescriptionParameter),
                status,
                context.NewState is ScheduledState scheduled ? Utc(scheduled.EnqueueAt) : Utc(context.BackgroundJob.CreatedAt),
                started ?? (finished && duration is not null ? now - duration : null),
                finished ? now : null,
                duration,
                attempts,
                Math.Max(attempts, 1 + RetriesOf(job)),
                (context.NewState as FailedState)?.Exception?.Message,
                (context.NewState as ProcessingState)?.ServerId,
                false,
                string.IsNullOrEmpty(recurringId) ? null : "recurring:" + recurringId),
            InJobList = true,
            IsNew = context.OldStateName is null,
            PreviousStatus = context.OldStateName is { } old ? ToStatus(old) : null
        });
    }

    /// <summary>Hangfire hands a job's parameters along with it. Only a storage that doesn't do that is asked for one.</summary>
    private static T? Parameter<T>(ApplyStateContext context, string name) =>
        context.BackgroundJob.ParametersSnapshot is { } known
            ? known.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value) ? SerializationHelper.Deserialize<T>(value) : default
            : context.Connection.GetJobParameter(context.BackgroundJob.Id, name) is { Length: > 0 } stored ? SerializationHelper.Deserialize<T>(stored)
            : default;
}

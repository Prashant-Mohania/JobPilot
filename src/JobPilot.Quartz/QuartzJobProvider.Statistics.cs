using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal sealed partial class QuartzJobProvider
{
    public async Task<StatsSummary> GetSummaryAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var oneTime = await GetPlannedAsync(recurring: false, allowedFunctions, cancellationToken);
        var recurring = await GetPlannedAsync(recurring: true, allowedFunctions, cancellationToken);
        var finished = await _history.CountByStatusAsync(Key, range, allowedFunctions, cancellationToken);
        var current = await _history.CountByStatusAsync(Key, null, allowedFunctions, cancellationToken);
        var running = await GetRunningAsync(allowedFunctions, cancellationToken);

        var inAnHour = DateTimeOffset.UtcNow.AddHours(1);
        return new StatsSummary(
            new StatusCounts(
                Scheduled: oneTime.Count,
                Queued: 0,
                Running: current.GetValueOrDefault(JobStatus.Running),
                Succeeded: finished.GetValueOrDefault(JobStatus.Succeeded),
                Failed: finished.GetValueOrDefault(JobStatus.Failed),
                Cancelled: finished.GetValueOrDefault(JobStatus.Cancelled),
                Skipped: finished.GetValueOrDefault(JobStatus.Skipped)),
            running.Count == 0 ? null : running.Max(r => r.Duration),
            recurring.Where(p => p.IsEnabled).Sum(p => FireTimes(p.Trigger, 3600).TakeWhile(t => t < inAnHour).Count()),
            oneTime.Count(p => p.Trigger.GetNextFireTimeUtc() < inAnHour));
    }

    public async Task<int> CountFailedAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) =>
        (await _history.CountByStatusAsync(Key, range, allowedFunctions, cancellationToken)).GetValueOrDefault(JobStatus.Failed);

    public Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions,
        CancellationToken cancellationToken = default) =>
        _pastDays.GetDaysAsync(Key, days, timeZone, allowedFunctions, async day =>
        {
            var counts = await _history.CountByStatusAsync(Key, day, allowedFunctions, cancellationToken);
            return new TimelineBucket(day.From, counts.GetValueOrDefault(JobStatus.Succeeded), counts.GetValueOrDefault(JobStatus.Failed),
                counts.GetValueOrDefault(JobStatus.Cancelled) + counts.GetValueOrDefault(JobStatus.Skipped));
        });

    public async Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var oneTime = await GetPlannedAsync(recurring: false, allowedFunctions, cancellationToken);
        var recurring = await GetPlannedAsync(recurring: true, allowedFunctions, cancellationToken);
        return oneTime.Where(p => p.IsEnabled).SelectMany(p => FireTimes(p.Trigger, 1).Select(at => new UpcomingRun(p.Id, p.Function, false, at)))
            .Concat(recurring.Where(p => p.IsEnabled).SelectMany(p => FireTimes(p.Trigger, count).Select(at => new UpcomingRun(p.Id, p.Function, true, at))))
            .OrderBy(r => r.At).ThenBy(r => r.Function, StringComparer.Ordinal)
            .Take(count)
            .ToList();
    }

    public async Task<IReadOnlyList<JobSummary>> GetRunningAsync(IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var (runs, _) = await _history.QueryAsync(Key, new RunHistoryQuery { Status = JobStatus.Running, AllowedFunctions = allowedFunctions, Take = 100 }, cancellationToken);
        return runs.Select(QuartzMapping.ToSummary).OrderByDescending(s => s.Duration ?? TimeSpan.Zero).ToList();
    }

    public async Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var (runs, _) = await _history.QueryAsync(Key, new RunHistoryQuery { Status = JobStatus.Failed, AllowedFunctions = allowedFunctions, Take = count }, cancellationToken);
        return runs.Select(QuartzMapping.ToSummary).ToList();
    }

    public async Task<string> GetChangeTokenAsync(CancellationToken cancellationToken = default)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var hash = new HashCode();
        foreach (var planned in (await GetPlannedAsync(true, null, cancellationToken)).Concat(await GetPlannedAsync(false, null, cancellationToken))
                     .OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            hash.Add(planned.Id);
            hash.Add(planned.IsEnabled);
            hash.Add(planned.Trigger.GetNextFireTimeUtc());
            hash.Add(planned.Description);
            hash.Add(planned.ArgumentsJson);
        }

        return $"{await _history.GetChangeTokenAsync(Key, cancellationToken)}|{hash.ToHashCode()}|{IsRunning(scheduler)}";
    }

    /// <summary>Future fire times. Quartz calendars (excluded days) aren't applied after the first one.</summary>
    private static IEnumerable<DateTimeOffset> FireTimes(ITrigger trigger, int count)
    {
        var next = trigger.GetNextFireTimeUtc();
        for (var i = 0; i < count && next is { } at; i++)
        {
            yield return at;
            next = trigger.GetFireTimeAfter(at);
        }
    }
}

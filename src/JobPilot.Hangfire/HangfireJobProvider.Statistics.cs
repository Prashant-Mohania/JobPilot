using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Hangfire;

internal sealed partial class HangfireJobProvider
{
    public Task<StatsSummary> GetSummaryAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        int Finished(JobStatus status) => Read(status, allowedFunctions).Count(r => r.At >= range.From && r.At < range.To);

        var now = DateTimeOffset.UtcNow;
        var inAnHour = now.AddHours(1);
        var scheduled = Read(JobStatus.Scheduled, allowedFunctions).ToList();
        var running = Read(JobStatus.Running, allowedFunctions).ToList();
        return Task.FromResult(new StatsSummary(
            new StatusCounts(
                Scheduled: scheduled.Count,
                Queued: Read(JobStatus.Queued, allowedFunctions).Count(),
                Running: running.Count,
                Succeeded: Finished(JobStatus.Succeeded),
                Failed: Finished(JobStatus.Failed),
                Cancelled: Finished(JobStatus.Cancelled),
                Skipped: 0),
            running.Min(r => r.At) is { } oldest ? now - oldest : null,
            GetRecurringJobs(allowedFunctions).Sum(r => NextRuns(r, now, 3600).TakeWhile(t => t < inAnHour).Count()),
            scheduled.Count(r => r.At < inAnHour)));
    }

    public Task<int> CountFailedAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read(JobStatus.Failed, allowedFunctions).Count(r => r.At >= range.From && r.At < range.To));

    public Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions,
        CancellationToken cancellationToken = default)
    {
        ILookup<DateTime, Row> ByDay(JobStatus status) => Read(status, allowedFunctions).Where(r => r.At is not null)
            .ToLookup(r => TimeZoneInfo.ConvertTime(r.At!.Value, timeZone).Date);

        var (succeeded, failed, cancelled) = (ByDay(JobStatus.Succeeded), ByDay(JobStatus.Failed), ByDay(JobStatus.Cancelled));
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).Date;
        return Task.FromResult<IReadOnlyList<TimelineBucket>>(Enumerable.Range(0, days).Select(i => today.AddDays(i + 1 - days))
            .Select(day => new TimelineBucket(new DateTimeOffset(day, timeZone.GetUtcOffset(day)), succeeded[day].Count(), failed[day].Count(), cancelled[day].Count()))
            .ToList());
    }

    public Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        return Task.FromResult<IReadOnlyList<UpcomingRun>>(Read(JobStatus.Scheduled, allowedFunctions).Where(r => r.At >= now)
            .Select(r => new UpcomingRun(r.Id, r.Function, false, r.At!.Value))
            .Concat(GetRecurringJobs(allowedFunctions).SelectMany(r => NextRuns(r, now, count).Select(at => new UpcomingRun(r.Id, FunctionNameOf(r), true, at))))
            .OrderBy(r => r.At).ThenBy(r => r.Function, StringComparer.Ordinal)
            .Take(count)
            .ToList());
    }

    public Task<IReadOnlyList<JobSummary>> GetRunningAsync(IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<JobSummary>>(Read(JobStatus.Running, allowedFunctions).OrderBy(r => r.At).Take(100)
            .Select(r => Load(r.Id)?.Summary).OfType<JobSummary>().Where(s => s.Status == JobStatus.Running).ToList());

    public Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<JobSummary>>(Read(JobStatus.Failed, allowedFunctions).OrderByDescending(r => r.At).Take(count)
            .Select(r => Load(r.Id)?.Summary).OfType<JobSummary>().Where(s => s.Status == JobStatus.Failed).ToList());

    public Task<string> GetChangeTokenAsync(CancellationToken cancellationToken = default)
    {
        var s = _storage.GetMonitoringApi().GetStatistics();
        var hash = new HashCode();
        foreach (var job in GetRecurringJobs(null).OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            hash.Add(job.Id);
            hash.Add(job.Cron);
            hash.Add(job.NextExecution);
            hash.Add(job.LastJobId);
            hash.Add(job.LastJobState);
        }

        return Task.FromResult(string.Join('|', s.Scheduled, s.Enqueued, s.Processing, s.Succeeded, s.Failed, s.Deleted, s.Servers, hash.ToHashCode()));
    }

    /// <summary>Upcoming runs from the cron, or only Hangfire's own next run when JobPilot can't read the expression.</summary>
    private static IEnumerable<DateTimeOffset> NextRuns(global::Hangfire.Storage.RecurringJobDto job, DateTimeOffset now, int count) =>
        TryFromHangfire(job.Cron, out var cron) ? Cron.Next(cron, now, ZoneOf(job), count)
        : Utc(job.NextExecution) is { } next ? new[] { next }
        : Array.Empty<DateTimeOffset>();
}

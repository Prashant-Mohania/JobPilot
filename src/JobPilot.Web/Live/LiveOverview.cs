using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Web.Live;

/// <summary>What the Overview loads once when it opens.</summary>
internal sealed record OverviewData(
    StatsSummary Summary,
    IReadOnlyList<TimelineBucket> Days,
    IReadOnlyList<UpcomingRun> Upcoming,
    IReadOnlyList<JobSummary> Failures,
    IReadOnlyList<JobSummary> Running,
    PagedResult<RecurringJobSummary> Recurring,
    PagedResult<JobSummary> DueWithinTheHour);

/// <summary>
/// The Overview's numbers and lists, kept current in memory. Runs that become older than the chosen range stay in the totals
/// until the page is loaded again, because nothing reports that.
/// </summary>
internal sealed class LiveOverview
{
    private const int MaxRunning = 100;
    private static readonly TimeSpan DueCountsAge = TimeSpan.FromMinutes(1);

    private readonly StatusTracker _tracker = new();
    private readonly TimeSpan _range;
    private readonly TimeZoneInfo _displayZone;
    private readonly TimeZoneInfo _schedulerZone;
    private readonly int _upcomingCount;
    private readonly int _failureCount;
    private readonly Dictionary<string, RecurringJobSummary> _recurring;
    private readonly bool _knowsAllRecurring;
    private readonly bool _knowsAllDue;
    private readonly Dictionary<string, UpcomingRun> _planned = new(StringComparer.Ordinal);
    private readonly List<UpcomingRun> _otherUpcoming;
    private List<TimelineBucket> _days;
    private List<JobSummary> _running;
    private bool _schedulesChanged;
    private DateTimeOffset _dueCountedAt;

    public LiveOverview(OverviewData data, TimeSpan range, TimeZoneInfo displayZone, TimeZoneInfo schedulerZone, DateTimeOffset now, int upcomingCount = 6, int failureCount = 5)
    {
        (_range, _displayZone, _schedulerZone, _upcomingCount, _failureCount) = (range, displayZone, schedulerZone, upcomingCount, failureCount);
        Summary = data.Summary;
        _days = data.Days.ToList();
        _running = data.Running.ToList();
        Failures = data.Failures;
        _recurring = data.Recurring.Items.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _knowsAllRecurring = data.Recurring.TotalCount <= data.Recurring.Items.Count;
        _knowsAllDue = data.DueWithinTheHour.TotalCount <= data.DueWithinTheHour.Items.Count;
        foreach (var job in data.DueWithinTheHour.Items.Where(j => j.ScheduledFor is not null))
        {
            _planned[job.Id] = new UpcomingRun(job.Id, job.Function, false, job.ScheduledFor!.Value);
        }

        foreach (var run in data.Upcoming.Where(u => !u.IsRecurring))
        {
            _planned[run.JobId] = run;
        }

        _otherUpcoming = data.Upcoming.Where(u => u.IsRecurring && !_recurring.ContainsKey(u.JobId)).ToList();
        _dueCountedAt = now;
        Upcoming = data.Upcoming.Take(upcomingCount).ToList();
    }

    public StatsSummary Summary { get; private set; }
    public IReadOnlyList<TimelineBucket> Days => _days;
    public IReadOnlyList<JobSummary> Running => _running;
    public IReadOnlyList<JobSummary> Failures { get; private set; }
    public IReadOnlyList<UpcomingRun> Upcoming { get; private set; }

    public void Apply(IReadOnlyList<JobChange> changes, DateTimeOffset now)
    {
        foreach (var change in changes)
        {
            if (change.Recurring is { } recurring)
            {
                _schedulesChanged = true;
                _otherUpcoming.RemoveAll(u => u.JobId == recurring.Id);
                if (change.Removed)
                {
                    _recurring.Remove(recurring.Id);
                }
                else
                {
                    _recurring[recurring.Id] = recurring;
                }
            }
            else if (change.Job is not null)
            {
                ApplyJob(change, now);
            }
        }

        // Running jobs get older and the next runs come closer with every group of changes, whatever is in it.
        _running = _running.Select(j => j.StartedAt is { } started ? j with { Duration = Later(now - started) } : j)
            .OrderByDescending(j => j.Duration ?? TimeSpan.Zero).Take(MaxRunning).ToList();
        Upcoming = NextRuns(now);
        Summary = Summary with { LongestRunning = _running.Count == 0 ? null : _running[0].Duration };
        CountDue(now);
    }

    private void ApplyJob(JobChange change, DateTimeOffset now)
    {
        var job = change.Job!;
        var shown = _running.FirstOrDefault(j => j.Id == job.Id)?.Status ?? Failures.FirstOrDefault(j => j.Id == job.Id)?.Status;
        var (from, to) = _tracker.Step(change, shown);
        // The same final status can be reported twice. Its time only counts once.
        if (from != to)
        {
            if (from is { } old)
            {
                Count(old, -1, change, now);
            }

            if (to is { } status)
            {
                Count(status, 1, change, now);
            }
        }

        _running.RemoveAll(j => j.Id == job.Id);
        if (to == JobStatus.Running)
        {
            _running.Add(job);
        }

        if (to == JobStatus.Failed || Failures.Any(j => j.Id == job.Id))
        {
            var others = Failures.Where(j => j.Id != job.Id);
            Failures = (to == JobStatus.Failed ? others.Prepend(job) : others).OrderByDescending(j => j.FinishedAt ?? j.ScheduledFor).Take(_failureCount).ToList();
        }

        _planned.Remove(job.Id);
        if (change.InJobList && to == JobStatus.Scheduled && job.ScheduledFor is { } at)
        {
            _planned[job.Id] = new UpcomingRun(job.Id, job.Function, false, at);
        }

        if (job.RecurringId is { } recurringId && change.NextRunAt is { } next && _recurring.TryGetValue(recurringId, out var recurring))
        {
            _recurring[recurringId] = recurring with { NextRunAt = next };
        }
    }

    private void Count(JobStatus status, int by, JobChange change, DateTimeOffset now)
    {
        var counts = Summary.Counts;
        var job = change.Job!;
        // A job that runs again after it failed no longer says when that was.
        var finishedAt = job.FinishedAt ?? (by > 0 ? now : Failures.FirstOrDefault(f => f.Id == job.Id)?.FinishedAt);
        var inRange = LiveRecurring.IsFinished(status) && finishedAt >= now - _range;
        int Moved(int value) => Math.Max(0, value + by);
        Summary = Summary with
        {
            Counts = status switch
            {
                JobStatus.Scheduled => change.InJobList ? counts with { Scheduled = Moved(counts.Scheduled) } : counts,
                JobStatus.Queued => counts with { Queued = Moved(counts.Queued) },
                JobStatus.Running => counts with { Running = Moved(counts.Running) },
                JobStatus.Succeeded when inRange => counts with { Succeeded = Moved(counts.Succeeded) },
                JobStatus.Failed when inRange => counts with { Failed = Moved(counts.Failed) },
                JobStatus.Cancelled when inRange => counts with { Cancelled = Moved(counts.Cancelled) },
                JobStatus.Skipped when inRange => counts with { Skipped = Moved(counts.Skipped) },
                _ => counts
            }
        };

        if (!LiveRecurring.IsFinished(status) || finishedAt is not { } finished || _days.Count == 0)
        {
            return;
        }

        var day = TimeZoneInfo.ConvertTime(finished, _displayZone).Date;
        DateTime DayOf(TimelineBucket bucket) => TimeZoneInfo.ConvertTime(bucket.Start, _displayZone).Date;
        while (DayOf(_days[^1]) < day)
        {
            var next = DayOf(_days[^1]).AddDays(1);
            _days = _days.Skip(1).Append(new TimelineBucket(new DateTimeOffset(next, _displayZone.GetUtcOffset(next)), 0, 0, 0)).ToList();
        }

        var index = _days.FindIndex(d => DayOf(d) == day);
        if (index >= 0)
        {
            var bucket = _days[index];
            _days[index] = status switch
            {
                JobStatus.Succeeded => bucket with { Succeeded = Moved(bucket.Succeeded) },
                JobStatus.Failed => bucket with { Failed = Moved(bucket.Failed) },
                _ => bucket with { Cancelled = Moved(bucket.Cancelled) }
            };
        }
    }

    private List<UpcomingRun> NextRuns(DateTimeOffset now)
    {
        foreach (var id in _planned.Where(p => p.Value.At < now.AddMinutes(-1)).Select(p => p.Key).ToList())
        {
            _planned.Remove(id);
        }

        return _planned.Values.Concat(_otherUpcoming)
            .Concat(_recurring.Values.SelectMany(r => NextRunsOf(r, now, _upcomingCount).Select(at => new UpcomingRun(r.Id, r.Function, true, at))))
            .Where(u => u.At >= now)
            .OrderBy(u => u.At).ThenBy(u => u.Function, StringComparer.Ordinal)
            .Take(_upcomingCount)
            .ToList();
    }

    private IEnumerable<DateTimeOffset> NextRunsOf(RecurringJobSummary job, DateTimeOffset now, int count) =>
        !job.IsEnabled || job.IsSystemPaused ? Array.Empty<DateTimeOffset>()
        : Cron.TryParse(job.Cron, out _) ? Cron.Next(job.Cron, now, LiveRecurring.ZoneOf(job, _schedulerZone), count)
        : job.NextRunAt is { } next ? new[] { next }
        : Array.Empty<DateTimeOffset>();

    /// <summary>Counting every run of the next hour takes a moment with schedules that run every second, so it isn't done for every change.</summary>
    private void CountDue(DateTimeOffset now)
    {
        var inAnHour = now.AddHours(1);
        if (_knowsAllDue)
        {
            Summary = Summary with { OneTimeDueNextHour = _planned.Values.Count(u => u.At >= now && u.At < inAnHour) };
        }

        if (_knowsAllRecurring && (_schedulesChanged || now - _dueCountedAt >= DueCountsAge))
        {
            Summary = Summary with { RecurringDueNextHour = _recurring.Values.Sum(r => NextRunsOf(r, now, 3600).TakeWhile(at => at < inAnHour).Count()) };
            (_schedulesChanged, _dueCountedAt) = (false, now);
        }
    }

    private static TimeSpan Later(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;
}

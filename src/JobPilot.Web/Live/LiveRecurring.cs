using JobPilot.Access;
using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Web.Live;

/// <summary>Keeps recurring jobs and their runs current from the reported changes.</summary>
internal static class LiveRecurring
{
    private const int RecentRunCount = 10;

    /// <summary>The order every provider lists recurring jobs in.</summary>
    public static int Order(RecurringJobSummary a, RecurringJobSummary b)
    {
        var byName = StringComparer.OrdinalIgnoreCase.Compare(a.Function, b.Function);
        return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
    }

    /// <summary>A schedule change doesn't always come with the runs, so what's already shown is kept.</summary>
    public static RecurringJobSummary Merge(RecurringJobSummary? shown, RecurringJobSummary changed) =>
        shown is null || changed.RecentStatuses.Count > 0
            ? changed
            : changed with { RecentStatuses = shown.RecentStatuses, LastRunAt = shown.LastRunAt, LastStatus = shown.LastStatus };

    /// <summary>The recurring job after one of its runs changed.</summary>
    /// <param name="justFinished">The run has a final status it didn't have before.</param>
    public static RecurringJobSummary WithRun(RecurringJobSummary job, JobChange change, bool justFinished, TimeZoneInfo zone, DateTimeOffset now)
    {
        var run = change.Job!;
        if (justFinished)
        {
            job = job with
            {
                LastRunAt = run.FinishedAt ?? run.ScheduledFor ?? now,
                LastStatus = run.Status,
                RecentStatuses = job.RecentStatuses.Append(run.Status).TakeLast(RecentRunCount).ToList()
            };
        }

        return job.IsEnabled && !job.IsSystemPaused ? job with { NextRunAt = change.NextRunAt ?? NextRun(job, zone, now) } : job;
    }

    public static DateTimeOffset? NextRun(RecurringJobSummary job, TimeZoneInfo zone, DateTimeOffset now) =>
        job.NextRunAt > now || !Cron.TryParse(job.Cron, out _) ? job.NextRunAt : Cron.NextOne(job.Cron, now, zone);

    public static TimeZoneInfo ZoneOf(RecurringJobSummary? job, TimeZoneInfo schedulerZone) =>
        PreferenceService.TryFindTimeZone(job?.TimeZoneId, out var own) ? own : schedulerZone;

    public static bool IsFinished(JobStatus? status) => status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled or JobStatus.Skipped;

    public static RecurringRun ToRun(JobSummary run) => new(
        run.Id, run.RecurringId ?? string.Empty, run.Status, run.ScheduledFor ?? run.StartedAt ?? DateTimeOffset.UtcNow, run.StartedAt, run.Duration, run.Attempts,
        run.Status == JobStatus.Skipped ? null : run.Error, run.Status == JobStatus.Skipped ? run.Error : null, run.Worker);

    /// <summary>The run list of one recurring job after a run changed.</summary>
    public static PagedResult<RecurringRun> Put(PagedResult<RecurringRun> runs, JobChange change) => LivePage.Put(
        runs, ToRun(change.Job!), r => r.Id, !change.Removed && (change.Job!.Status != JobStatus.Scheduled || runs.Items.Any(r => r.Id == change.Job.Id)),
        (a, b) => b.ScheduledFor.CompareTo(a.ScheduledFor), isNew: change.IsNew);
}

/// <summary>The rows of the Recurring page.</summary>
internal sealed class LiveRecurringList
{
    private readonly StatusTracker _tracker = new();
    private readonly TimeZoneInfo _zone;
    private readonly string? _search;
    private readonly bool? _enabled;

    public LiveRecurringList(PagedResult<RecurringJobSummary> page, TimeZoneInfo schedulerZone, string? search = null, bool? enabled = null)
    {
        Page = page;
        _zone = schedulerZone;
        _search = search?.Trim();
        _enabled = enabled;
    }

    public PagedResult<RecurringJobSummary> Page { get; private set; }

    /// <summary>Applies a change, also to <paramref name="open"/>, the job in the side panel, which may be on another page.</summary>
    public RecurringJobSummary? Apply(JobChange change, RecurringJobSummary? open, DateTimeOffset now)
    {
        if (change.Recurring is { } changed)
        {
            var row = Page.Items.FirstOrDefault(j => j.Id == changed.Id);
            var merged = LiveRecurring.Merge(row ?? (open?.Id == changed.Id ? open : null), changed);
            var belongs = !change.Removed && Matches(merged);
            Page = row is null && !belongs ? Page : LivePage.Put(Page, merged, j => j.Id, belongs, LiveRecurring.Order, isNew: change.IsNew);
            return open?.Id != changed.Id ? open : change.Removed ? null : merged;
        }

        if (change.Job is { RecurringId: { } id } run)
        {
            var (from, to) = _tracker.Step(change);
            var justFinished = LiveRecurring.IsFinished(to) && !LiveRecurring.IsFinished(from);
            RecurringJobSummary Update(RecurringJobSummary job) =>
                job.Id == id && !change.Removed ? LiveRecurring.WithRun(job, change, justFinished, LiveRecurring.ZoneOf(job, _zone), now) : job;

            Page = Page with { Items = Page.Items.Select(Update).ToList() };
            return open is null ? null : Update(open);
        }

        return open;
    }

    private bool Matches(RecurringJobSummary job) =>
        (_enabled is null || job.IsEnabled == _enabled) &&
        (string.IsNullOrEmpty(_search) || job.Id == _search || LiveText.Contains(job.Function, _search) || LiveText.Contains(job.Description, _search));
}

using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Web.Live;

/// <summary>
/// Follows jobs from one status to the next, so counts move by exactly one however often a change is reported.
/// Start a new one whenever the page loads its counts.
/// </summary>
internal sealed class StatusTracker
{
    private const int MaxRemembered = 10_000;
    private readonly Dictionary<string, JobStatus?> _last = new(StringComparer.Ordinal);

    /// <param name="shown">The status the page shows for this job, if it does.</param>
    /// <returns>The status the job leaves and the one it gets. Null stands for not existing.</returns>
    public (JobStatus? From, JobStatus? To) Step(JobChange change, JobStatus? shown = null)
    {
        var job = change.Job!;
        JobStatus? from = _last.TryGetValue(job.Id, out var last) ? last
            : shown ?? (change.IsNew ? null : change.PreviousStatus ?? (change.Removed ? null : Before(job.Status)));
        JobStatus? to = change.Removed ? null : job.Status;
        if (from is null && to is null)
        {
            return (null, null); // a removal without details; one with details may follow
        }

        if (_last.Count >= MaxRemembered)
        {
            _last.Clear();
        }

        _last[job.Id] = to;
        return (from, to);
    }

    private static JobStatus Before(JobStatus status) => status switch
    {
        JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled => JobStatus.Running,
        _ => JobStatus.Scheduled
    };
}

internal static class LivePage
{
    /// <summary>Puts a changed item in a loaded page: updates it, removes it when it no longer belongs, or adds it where it sorts.</summary>
    /// <param name="total">How many items there are on all pages now. Null means: work it out from this page.</param>
    /// <param name="isNew">The item didn't exist before, so it counts even when it belongs on another page.</param>
    public static PagedResult<T> Put<T>(PagedResult<T> page, T item, Func<T, string> id, bool belongs, Comparison<T> order, int? total = null, bool isNew = false)
    {
        var items = page.Items.ToList();
        var index = items.FindIndex(i => id(i) == id(item));
        var shown = index >= 0;
        if (shown)
        {
            items.RemoveAt(index);
        }

        var added = false;
        if (belongs)
        {
            // An item keeps its place unless it now sorts differently.
            var place = shown && Fits(items, index, item, order) ? index : items.FindIndex(i => order(item, i) < 0);
            place = place < 0 ? items.Count : place;
            if ((place > 0 || page.Page == 1 || shown) && place < page.PageSize)
            {
                items.Insert(place, item);
                added = true;
            }
        }

        var change = shown ? (belongs ? 0 : -1) : added || (belongs && isNew) ? 1 : 0;
        return page with { Items = items.Take(page.PageSize).ToList(), TotalCount = Math.Max(0, total ?? page.TotalCount + change) };
    }

    private static bool Fits<T>(List<T> items, int index, T item, Comparison<T> order) =>
        (index == 0 || order(items[index - 1], item) <= 0) && (index == items.Count || order(item, items[index]) <= 0);
}

/// <summary>The rows and counts of the Jobs page.</summary>
internal sealed class LiveJobList
{
    private readonly StatusTracker _tracker = new();
    private readonly Dictionary<JobStatus, int> _counts;

    public LiveJobList(PagedResult<JobSummary> page, IReadOnlyDictionary<JobStatus, int> counts, JobStatus? status = null, string? search = null, string? function = null)
    {
        Page = page;
        _counts = new Dictionary<JobStatus, int>(counts);
        (Status, Search, Function) = (status, search?.Trim(), function);
        All = counts.Values.Sum();
    }

    public PagedResult<JobSummary> Page { get; private set; }

    public int All { get; private set; }

    private JobStatus? Status { get; }
    private string? Search { get; }
    private string? Function { get; }

    public int CountOf(JobStatus status) => _counts.GetValueOrDefault(status);

    public void Apply(JobChange change)
    {
        if (change.Job is not { } job)
        {
            return;
        }

        var row = Page.Items.FirstOrDefault(j => j.Id == job.Id);
        if (row is null && !change.InJobList)
        {
            return;
        }

        // A removal may only name the id. Then the row on the page is all that is known about the job.
        var known = change.Removed && job.Function.Length == 0 ? row : job;
        if (row is null && (known is null ? !HasNoFilter : !Matches(known)))
        {
            return;
        }

        var (from, to) = _tracker.Step(change, row?.Status);
        if (from is { } old)
        {
            Add(old, -1);
        }

        if (to is { } now)
        {
            Add(now, 1);
        }

        var total = Status is { } filter ? CountOf(filter) : All;
        if (known is null)
        {
            Page = Page with { TotalCount = total };
            return;
        }

        var shown = row is null ? job : job with { IsChainRoot = job.IsChainRoot || row.IsChainRoot, Description = job.Description ?? row.Description };
        Page = LivePage.Put(Page, change.Removed ? known : shown, j => j.Id, !change.Removed && Matches(job) && (Status is null || job.Status == Status), Newest, total);
    }

    private void Add(JobStatus status, int count)
    {
        _counts[status] = Math.Max(0, CountOf(status) + count);
        All = Math.Max(0, All + count);
    }

    private bool HasNoFilter => string.IsNullOrEmpty(Function) && string.IsNullOrEmpty(Search);

    private bool Matches(JobSummary job) =>
        (string.IsNullOrEmpty(Function) || job.Function == Function) &&
        (string.IsNullOrEmpty(Search) || job.Id == Search || LiveText.Contains(job.Function, Search) || LiveText.Contains(job.Description, Search));

    private static int Newest(JobSummary a, JobSummary b) =>
        (b.ScheduledFor ?? DateTimeOffset.MinValue).CompareTo(a.ScheduledFor ?? DateTimeOffset.MinValue);
}

internal static class LiveText
{
    public static bool Contains(string? text, string term) => text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
}

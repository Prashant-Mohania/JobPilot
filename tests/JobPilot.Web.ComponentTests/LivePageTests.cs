using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Options;
using JobPilot.Providers;
using JobPilot.Web.Live;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Web.ComponentTests;

/// <summary>What open pages do with reported changes. Nothing here has a database.</summary>
public class LivePageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 30, TimeSpan.Zero);

    private static JobSummary Job(string id, JobStatus status, int minute = 0, string function = "F", string? parent = null) => new(
        id, function, null, status, Now.AddMinutes(minute), status == JobStatus.Scheduled ? null : Now.AddSeconds(-5),
        LiveRecurring.IsFinished(status) ? Now : null, null, 1, 1, status == JobStatus.Failed ? "boom" : null, "node", false, parent);

    private static JobChange Change(JobSummary job, JobStatus? before) =>
        new() { Provider = "fake", Job = job, InJobList = job.ParentId is null, IsNew = before is null, PreviousStatus = before, At = DateTimeOffset.UtcNow };

    private static JobChange Gone(string id, JobStatus? before = null) =>
        new() { Provider = "fake", Job = JobChange.RemovedJob(id), InJobList = true, Removed = true, PreviousStatus = before, At = DateTimeOffset.UtcNow };

    private static LiveJobList List(JobStatus? filter = null, string? search = null, int pageSize = 3, int page = 1, params JobSummary[] jobs)
    {
        var shown = jobs.Where(j => filter is null || j.Status == filter).ToList();
        return new LiveJobList(new PagedResult<JobSummary>(shown.Skip((page - 1) * pageSize).Take(pageSize).ToList(), shown.Count, page, pageSize),
            jobs.GroupBy(j => j.Status).ToDictionary(g => g.Key, g => g.Count()), filter, search);
    }

    private static string Rows(LiveJobList list) => string.Join(' ', list.Page.Items.Select(j => j.Id));

    [Fact]
    public void A_job_moves_through_the_counts_once_however_often_it_is_reported()
    {
        var list = List(jobs: Job("a", JobStatus.Succeeded));
        list.Apply(Change(Job("b", JobStatus.Scheduled, 1), null));
        list.Apply(Change(Job("b", JobStatus.Scheduled, 1), null));
        Assert.Equal((2, 1), (list.All, list.CountOf(JobStatus.Scheduled)));

        list.Apply(Change(Job("b", JobStatus.Running, 1), JobStatus.Scheduled));
        list.Apply(Change(Job("b", JobStatus.Succeeded, 1), JobStatus.Running));
        list.Apply(Change(Job("b", JobStatus.Succeeded, 1), JobStatus.Running));
        Assert.Equal((2, 0, 0, 2), (list.All, list.CountOf(JobStatus.Scheduled), list.CountOf(JobStatus.Running), list.CountOf(JobStatus.Succeeded)));
        Assert.Equal("b a", Rows(list));

        list.Apply(Gone("b"));
        list.Apply(Gone("b"));
        Assert.Equal((1, 1, "a"), (list.All, list.CountOf(JobStatus.Succeeded), Rows(list)));
    }

    [Fact]
    public void A_job_on_another_page_only_changes_the_counts()
    {
        var list = List(jobs: [Job("d", JobStatus.Scheduled, 4), Job("c", JobStatus.Scheduled, 3), Job("b", JobStatus.Scheduled, 2), Job("a", JobStatus.Scheduled, 1)]);
        list.Apply(Change(Job("a", JobStatus.Running, 1), JobStatus.Scheduled));
        Assert.Equal(("d c b", 3, 1, 4), (Rows(list), list.CountOf(JobStatus.Scheduled), list.CountOf(JobStatus.Running), list.Page.TotalCount));

        list.Apply(Change(Job("e", JobStatus.Scheduled, 5), null)); // newest first, and the page stays full
        Assert.Equal(("e d c", 5), (Rows(list), list.Page.TotalCount));
    }

    [Fact]
    public void Filters_apply_to_changes_too()
    {
        var running = List(JobStatus.Running, jobs: [Job("a", JobStatus.Running), Job("b", JobStatus.Scheduled)]);
        running.Apply(Change(Job("a", JobStatus.Failed), JobStatus.Running));
        Assert.Equal((string.Empty, 0, 1), (Rows(running), running.Page.TotalCount, running.CountOf(JobStatus.Failed)));
        running.Apply(Change(Job("b", JobStatus.Running), JobStatus.Scheduled));
        Assert.Equal(("b", 1), (Rows(running), running.Page.TotalCount));

        var searched = List(search: "mail", jobs: Job("a", JobStatus.Running, function: "Mail.Send"));
        searched.Apply(Change(Job("b", JobStatus.Running, function: "Other"), null));
        Assert.Equal(("a", 1), (Rows(searched), searched.All));
    }

    [Fact]
    public void Runs_of_recurring_jobs_stay_out_of_the_job_list_unless_the_scheduler_lists_them()
    {
        var list = List();
        var run = Change(Job("r", JobStatus.Running, parent: "recurring:x"), null);
        list.Apply(run);
        Assert.Equal(0, list.All);
        list.Apply(run with { InJobList = true });
        Assert.Equal(("r", 1), (Rows(list), list.All));
    }

    private static RecurringJobSummary Recurring(string id, string function, bool enabled = true, params JobStatus[] recent) =>
        new(id, function, null, "0 * * * * *", enabled, Now.AddSeconds(-1), null, null, recent, 0);

    [Fact]
    public void A_finished_run_updates_its_recurring_job()
    {
        var list = new LiveRecurringList(new PagedResult<RecurringJobSummary>([Recurring("x", "F", recent: Enumerable.Repeat(JobStatus.Succeeded, 10).ToArray())], 1, 1, 25), TimeZoneInfo.Utc);
        list.Apply(Change(Job("r", JobStatus.Running, parent: "recurring:x"), null), null, Now);
        var finished = Change(Job("r", JobStatus.Failed, parent: "recurring:x"), JobStatus.Running);
        list.Apply(finished, null, Now);
        list.Apply(finished, null, Now);

        var job = Assert.Single(list.Page.Items);
        Assert.Equal((10, 1, JobStatus.Failed), (job.RecentStatuses.Count, job.RecentStatuses.Count(s => s == JobStatus.Failed), job.LastStatus));
        Assert.Equal(Now.AddSeconds(30), job.NextRunAt); // worked out from the schedule
    }

    [Fact]
    public void Schedule_changes_keep_the_runs_already_shown_and_follow_the_filters()
    {
        var list = new LiveRecurringList(new PagedResult<RecurringJobSummary>([Recurring("b", "B", recent: JobStatus.Succeeded)], 1, 1, 25), TimeZoneInfo.Utc, enabled: true);
        list.Apply(new JobChange { Recurring = Recurring("a", "A"), IsNew = true }, null, Now);
        list.Apply(new JobChange { Recurring = Recurring("b", "B") with { Cron = "0 0 * * * *" } }, null, Now);
        Assert.Equal(["a", "b"], list.Page.Items.Select(j => j.Id));
        Assert.Equal(("0 0 * * * *", 1, 2), (list.Page.Items[1].Cron, list.Page.Items[1].RecentStatuses.Count, list.Page.TotalCount));

        list.Apply(new JobChange { Recurring = Recurring("b", "B", enabled: false) }, null, Now); // "Active only" is on
        Assert.Equal((1, 1), (list.Page.Items.Count, list.Page.TotalCount));
        Assert.Null(list.Apply(new JobChange { Recurring = JobChange.RemovedRecurring("a"), Removed = true }, Recurring("a", "A"), Now));
        Assert.Empty(list.Page.Items);
    }

    [Fact]
    public void A_chain_follows_its_steps()
    {
        ChainStepInfo Step(string id, int order) => new(id, order, "F", StepCondition.OnSuccess, JobStatus.Scheduled, null, null, "{}");
        var steps = new[] { Step("1", 0), Step("2", 1) };
        var summary = new ChainSummary("1", "Nightly", null, 2, JobStatus.Scheduled, Now, null) { Steps = steps };
        var (page, open) = (new PagedResult<ChainSummary>([summary], 1, 1, 25), new ChainDetail(summary, steps));
        void Apply(JobChange change) => (page, open) = (LiveChains.Apply(page, change, null), LiveChains.Apply(open!, change));

        Apply(Change(Job("1", JobStatus.Succeeded), JobStatus.Running));
        Assert.Equal((JobStatus.Running, JobStatus.Running), (page.Items[0].Status, open.Summary.Status)); // the second step is still to come
        Apply(Change(Job("2", JobStatus.Failed, parent: "1"), JobStatus.Running));
        Assert.Equal((JobStatus.Failed, JobStatus.Failed, "boom", "{}"), (page.Items[0].Status, open.Summary.Status, open.Steps[1].Error, open.Steps[1].ArgumentsJson));

        Apply(new JobChange { Chain = open, Removed = true });
        Assert.Empty(page.Items);
        Assert.Null(open);
    }

    private static LiveOverview Overview(params JobSummary[] running) => new(
        new OverviewData(new StatsSummary(StatusCounts.Empty with { Scheduled = 1, Running = running.Length, Succeeded = 5 }, null, 60, 1),
            [new TimelineBucket(Now.Date.AddDays(-1), 0, 0, 0), new TimelineBucket(new DateTimeOffset(Now.Date, TimeSpan.Zero), 5, 0, 0)],
            [new UpcomingRun("x", "Every minute", true, Now.AddSeconds(30)), new UpcomingRun("once", "F", false, Now.AddMinutes(1))],
            [], running,
            new PagedResult<RecurringJobSummary>([Recurring("x", "Every minute")], 1, 1, 200),
            new PagedResult<JobSummary>([Job("once", JobStatus.Scheduled, 1)], 1, 1, 200)),
        TimeSpan.FromHours(24), TimeZoneInfo.Utc, TimeZoneInfo.Utc, Now);

    [Fact]
    public void The_overview_counts_a_run_from_start_to_finish()
    {
        var overview = Overview();
        overview.Apply([Change(Job("once", JobStatus.Running, 1), JobStatus.Scheduled)], Now);
        Assert.Equal((0, 1, 0), (overview.Summary.Counts.Scheduled, overview.Summary.Counts.Running, overview.Summary.OneTimeDueNextHour));
        Assert.Equal("once", Assert.Single(overview.Running).Id);
        Assert.Equal(TimeSpan.FromSeconds(5), overview.Summary.LongestRunning);
        Assert.All(overview.Upcoming, u => Assert.Equal("x", u.JobId));

        overview.Apply([Change(Job("once", JobStatus.Failed, 1), JobStatus.Running)], Now);
        Assert.Equal((0, 1, 5), (overview.Summary.Counts.Running, overview.Summary.Counts.Failed, overview.Summary.Counts.Succeeded));
        Assert.Equal((5, 1), (overview.Days[^1].Succeeded, overview.Days[^1].Failed));
        Assert.Equal("once", Assert.Single(overview.Failures).Id);
        Assert.Empty(overview.Running);
        Assert.Null(overview.Summary.LongestRunning);
    }

    [Fact]
    public void The_overview_knows_what_runs_next_and_starts_a_new_day()
    {
        var overview = Overview();
        var tomorrow = Now.AddDays(1);
        overview.Apply([Change(Job("r", JobStatus.Succeeded, parent: "recurring:x") with { FinishedAt = tomorrow }, null)], tomorrow);
        Assert.Equal((2, 5, 1), (overview.Days.Count, overview.Days[0].Succeeded, overview.Days[1].Succeeded));
        Assert.Equal(6, overview.Upcoming.Count);
        Assert.Equal(tomorrow.AddSeconds(30), overview.Upcoming[0].At);

        overview.Apply([new JobChange { Recurring = Recurring("x", "Every minute", enabled: false) }], tomorrow);
        Assert.Empty(overview.Upcoming);
        Assert.Equal(0, overview.Summary.RecurringDueNextHour);
    }

    [Fact]
    public async Task A_page_only_gets_news_about_functions_its_user_may_see()
    {
        var services = new ServiceCollection();
        services.AddJobPilotWorker();
        await using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<JobChangeMonitor>();
        await monitor.StartAsync(CancellationToken.None);

        var shown = new List<string>();
        using var feed = new LiveFeed(monitor, "fake", run => run(), changes =>
        {
            shown.AddRange(changes.Select(c => c.AccessOf ?? $"{c.Job!.Id}:{c.Job.Status}"));
            return Task.CompletedTask;
        });

        var before = Change(Job("loaded", JobStatus.Succeeded), JobStatus.Running) with { At = DateTimeOffset.UtcNow.AddSeconds(-1) };
        await feed.LoadAsync(async () =>
        {
            monitor.Publish(before);
            monitor.Publish(Change(Job("meanwhile", JobStatus.Running), null));
            await Task.Delay(600);
            Assert.Empty(shown); // the page isn't there yet
            return ["F"];
        });
        Assert.Equal(["meanwhile:Running"], shown);

        shown.Clear();
        var now = DateTimeOffset.UtcNow;
        monitor.Publish(Change(Job("secret", JobStatus.Running, function: "Other"), null));
        monitor.Publish(Change(Job("elsewhere", JobStatus.Running), null) with { Provider = "another" });
        monitor.Publish(Change(Job("a", JobStatus.Succeeded), JobStatus.Running) with { At = now });
        monitor.Publish(Change(Job("a", JobStatus.Running), JobStatus.Scheduled) with { At = now.AddMilliseconds(-1) }); // read earlier, reported later
        monitor.Publish(new JobChange { AccessOf = "*" });
        await Task.Delay(600);
        Assert.Equal(["a:Succeeded", "*"], shown);
        await monitor.StopAsync(CancellationToken.None);
    }
}

using JobPilot.Access;
using JobPilot.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace JobPilot.Providers.Tests;

[JobGroup("grp_quartz", "Quartz tests")]
[JobFunction("Quartz.Ok")]
public sealed class QuartzOkJob : IJob
{
    public string? Customer { get; set; }
    public int Amount { get; set; }

    public Task Execute(IJobExecutionContext context) =>
        Customer == "check" && Amount != 42 ? throw new InvalidOperationException($"Amount was {Amount}") : Task.CompletedTask;
}

[JobFunction("Quartz.Fail")]
public sealed class QuartzFailJob : IJob
{
    public Task Execute(IJobExecutionContext context) => throw new InvalidOperationException("boom");
}

[JobFunction("Quartz.Slow")]
public sealed class QuartzSlowJob : IJob
{
    public Task Execute(IJobExecutionContext context) => Task.Delay(TimeSpan.FromMinutes(2), context.CancellationToken);
}

/// <summary>No attribute: only known to JobPilot because the host scheduled it.</summary>
public sealed class QuartzHostJob : IJob
{
    public Task Execute(IJobExecutionContext context) => Task.CompletedTask;
}

public sealed class QuartzProviderTests : IAsyncLifetime
{
    private static readonly string HostFunction = typeof(QuartzHostJob).FullName!;

    private ProviderHost _host = default!;

    public async Task InitializeAsync() => _host = await StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static Task<ProviderHost> StartAsync(string? file = null) => ProviderHost.StartAsync(
        services =>
        {
            services.AddQuartz(q =>
            {
                q.AddJob<QuartzHostJob>(j => j.WithIdentity("host-job").StoreDurably());
                q.AddTrigger(t => t.ForJob("host-job").WithIdentity("last-day").WithCronSchedule("0 0 12 L * ?", c => c.InTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"))));
                q.AddTrigger(t => t.ForJob("host-job").WithIdentity("every-hour").StartAt(DateTimeOffset.UtcNow.AddHours(1)).WithSimpleSchedule(s => s.WithIntervalInHours(1).RepeatForever()));
            });
            services.AddQuartzHostedService();
        },
        jobPilot => jobPilot.AddQuartzProvider(), file);

    [Fact]
    public async Task Finds_marked_jobs_and_jobs_the_host_scheduled()
    {
        var names = (await _host.Provider.GetFeature<IFunctionCatalog>()!.GetFunctionsAsync()).Select(f => f.Name).ToList();
        Assert.Contains("Quartz.Ok", names);
        Assert.Contains(HostFunction, names);
    }

    [Fact]
    public async Task Runs_a_job_with_typed_arguments_and_keeps_its_history()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest
        {
            Function = "Quartz.Ok", Description = "first", ArgumentsJson = """{"customer":"check","amount":42}"""
        });
        var job = await _host.WaitForAsync(id, JobStatus.Succeeded, JobStatus.Failed);
        Assert.Equal(JobStatus.Succeeded, job.Summary.Status);
        Assert.Null(job.Summary.Error);
        Assert.Equal("first", job.Summary.Description);
        Assert.Contains("42", job.ArgumentsJson);

        var again = await _host.Jobs.RetryAsync(id);
        Assert.NotEqual(id, again);
        Assert.Equal(JobStatus.Succeeded, (await _host.WaitForAsync(again, JobStatus.Succeeded, JobStatus.Failed)).Summary.Status);

        Assert.Equal(1, await _host.Jobs.DeleteAsync(new[] { id }));
        Assert.Null(await _host.Jobs.GetAsync(id));
    }

    [Fact]
    public async Task Records_the_error_a_job_threw_not_Quartzs_wrapper()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Fail" });
        var job = await _host.WaitForAsync(id, JobStatus.Failed);
        Assert.Equal("boom", job.Summary.Error);
        Assert.Contains(nameof(QuartzFailJob), job.ErrorStackTrace);

        var summary = await _host.Statistics.GetSummaryAsync(TimeRange.LastHours(1, DateTimeOffset.UtcNow.AddMinutes(1)), null);
        Assert.Equal(1, summary.Counts.Failed);
        Assert.Equal(1, (await _host.Statistics.GetDailyTimelineAsync(2, TimeZoneInfo.Utc, null))[^1].Failed);
        Assert.Equal(id, Assert.Single(await _host.Statistics.GetRecentFailuresAsync(5, null)).Id);
        Assert.Empty(await _host.Statistics.GetRecentFailuresAsync(5, new[] { "Quartz.Ok" }));
    }

    [Fact]
    public async Task Stops_a_running_job()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Slow" });
        await _host.WaitForAsync(id, JobStatus.Running);
        Assert.Equal(JobStatus.Running, Assert.Single((await _host.Jobs.QueryAsync(new JobQuery())).Items).Status);
        await Assert.ThrowsAsync<JobPilotValidationException>(() => _host.Jobs.DeleteAsync(new[] { id }));
        Assert.True(await _host.Jobs.CancelAsync(id));
        await _host.WaitForAsync(id, JobStatus.Cancelled);
        Assert.False(await _host.Jobs.CancelAsync(id));
    }

    [Fact]
    public async Task Scheduled_jobs_can_be_changed_listed_and_deleted()
    {
        var at = DateTimeOffset.UtcNow.AddHours(3);
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok", RunAt = at });
        await _host.Jobs.UpdateAsync(id, new OneTimeJobRequest { Function = "Quartz.Fail", RunAt = at.AddHours(1), Description = "moved" });

        var job = Assert.Single((await _host.Jobs.QueryAsync(new JobQuery { Status = JobStatus.Scheduled })).Items);
        Assert.Equal((id, "Quartz.Fail", "moved"), (job.Id, job.Function, job.Description));
        Assert.Equal(at.AddHours(1).ToUnixTimeSeconds(), job.ScheduledFor!.Value.ToUnixTimeSeconds());

        Assert.Equal(1, await _host.Jobs.DeleteAsync(new[] { id }));
        Assert.Empty((await _host.Jobs.QueryAsync(new JobQuery())).Items);
    }

    [Fact]
    public async Task Pages_run_on_from_waiting_jobs_to_finished_ones()
    {
        for (var i = 0; i < 3; i++)
        {
            await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok", RunAt = DateTimeOffset.UtcNow.AddHours(1 + i) });
            await _host.WaitForAsync(await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok" }), JobStatus.Succeeded);
        }

        var pages = new List<JobSummary>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await _host.Jobs.QueryAsync(new JobQuery { Page = page, PageSize = 2 });
            Assert.Equal(6, result.TotalCount);
            pages.AddRange(result.Items);
        }

        Assert.Equal(6, pages.Select(j => j.Id).Distinct().Count());
        Assert.Equal(3, pages.Take(3).Count(j => j.Status == JobStatus.Scheduled));
    }

    [Fact]
    public async Task Recurring_jobs_can_be_paused_changed_and_run_now()
    {
        var id = await _host.Recurring.CreateAsync(new RecurringJobRequest { Function = "Quartz.Ok", Cron = "0 0 3 * * 1-5", Description = "nightly" });
        var job = (await _host.Recurring.GetAsync(id))!;
        Assert.True(job.Summary.IsEnabled);
        Assert.Equal(Cron.NextOne("0 0 3 * * 1-5", DateTimeOffset.UtcNow, TimeZoneInfo.Utc), job.Summary.NextRunAt);

        await _host.Recurring.SetEnabledAsync(id, false);
        job = (await _host.Recurring.GetAsync(id))!;
        Assert.False(job.Summary.IsEnabled);
        Assert.Null(job.Summary.NextRunAt);

        // Changing a paused job, even its function, keeps it paused and keeps its id.
        await _host.Recurring.UpdateAsync(id, new RecurringJobRequest { Function = "Quartz.Fail", Cron = "0 30 4 * * *", IsEnabled = false });
        job = (await _host.Recurring.GetAsync(id))!;
        Assert.Equal(("Quartz.Fail", "0 30 4 * * *", false), (job.Summary.Function, job.Summary.Cron, job.Summary.IsEnabled));

        await _host.Recurring.TriggerAsync(id);
        var run = await _host.WaitForRunAsync(id, JobStatus.Failed);
        Assert.Equal("Quartz.Fail", await _host.Recurring.GetRunFunctionAsync(run.Id));
        Assert.Equal(new[] { JobStatus.Failed }, (await _host.Recurring.GetAsync(id))!.Summary.RecentStatuses);
        Assert.Empty((await _host.Jobs.QueryAsync(new JobQuery())).Items); // it's a run, not a one-time job

        await _host.Recurring.SetEnabledAsync(id, true);
        Assert.NotNull((await _host.Recurring.GetAsync(id))!.Summary.NextRunAt);
        await _host.Recurring.DeleteAsync(id);
        Assert.Null(await _host.Recurring.GetAsync(id));
    }

    [Fact]
    public async Task Records_scheduled_runs()
    {
        var id = await _host.Recurring.CreateAsync(new RecurringJobRequest { Function = "Quartz.Ok", Cron = "* * * * * *" });
        await _host.WaitForRunAsync(id, JobStatus.Succeeded);
    }

    [Fact]
    public async Task Shows_schedules_from_code_that_are_not_plain_cron()
    {
        var jobs = (await _host.Recurring.QueryAsync(new RecurringJobQuery())).Items;
        Assert.Equal(2, jobs.Count);
        var lastDay = jobs.Single(j => j.Cron.Length > 0);
        Assert.Contains("last day", Cron.Describe(lastDay));
        Assert.Equal("Asia/Kolkata", lastDay.TimeZoneId);
        Assert.Equal("Every 1h", Cron.Describe(jobs.Single(j => j.Cron.Length == 0)));
        Assert.All(jobs, j => Assert.NotNull(j.NextRunAt));

        await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            _host.Recurring.UpdateAsync(lastDay.Id, new RecurringJobRequest { Function = "Quartz.Ok", Cron = "0 0 1 * * *" }));
    }

    [Fact]
    public async Task The_scheduler_can_be_stopped_and_started_again()
    {
        var host = _host.Provider.GetFeature<IHostController>()!;
        for (var i = 0; i < 50 && (await host.GetStatusAsync()).State != HostState.Running; i++)
        {
            await Task.Delay(100);
        }

        await host.ControlAsync(HostAction.Stop);
        Assert.Equal(HostState.Stopped, (await host.GetStatusAsync()).State);
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok" });
        await Task.Delay(500);
        Assert.Equal(JobStatus.Scheduled, (await _host.Jobs.GetAsync(id))!.Summary.Status);

        await host.ControlAsync(HostAction.Start);
        await _host.WaitForAsync(id, JobStatus.Succeeded);
    }

    [Fact]
    public async Task The_change_token_moves_when_something_changes_and_not_otherwise()
    {
        var before = await _host.Statistics.GetChangeTokenAsync();
        Assert.Equal(before, await _host.Statistics.GetChangeTokenAsync());
        await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok", RunAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.NotEqual(before, await _host.Statistics.GetChangeTokenAsync());
    }

    [Fact]
    public async Task Group_scoped_users_only_see_and_run_their_own_jobs()
    {
        await _host.WaitForAsync(await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Fail" }), JobStatus.Failed);
        var service = await _host.SignInAsync(BuiltInRoles.OperatorId, "grp_quartz");

        Assert.Equal("Quartz.Ok", Assert.Single(await service.GetFunctionsAsync()).Name);
        Assert.Empty((await service.QueryJobsAsync(new JobQuery())).Items);
        Assert.Empty((await service.QueryRecurringAsync(new RecurringJobQuery())).Items);
        Assert.Equal(0, (await service.GetSummaryAsync(TimeRange.LastHours(24))).Counts.Failed);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateJobAsync(new OneTimeJobRequest { Function = "Quartz.Fail" }));
    }

    [Fact]
    public async Task Retries_are_refused_because_Quartz_has_none()
    {
        var service = await _host.SignInAsync(BuiltInRoles.AdminId);
        var error = await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            service.CreateJobAsync(new OneTimeJobRequest { Function = "Quartz.Ok", Retries = 3 }));
        Assert.Contains("Quartz.NET", error.Message);
    }

    [Fact]
    public async Task Runs_cut_off_by_a_restart_are_marked_failed()
    {
        var file = Path.Combine(Path.GetTempPath(), $"jobpilot-providers-{Guid.NewGuid():N}.db");
        string id;
        var first = await StartAsync(file);
        try
        {
            id = "interrupted";
            await first.Services.GetRequiredService<IRunHistoryStore>().SaveAsync(new RunRecord
            {
                Id = id, Provider = "quartz", Function = "Quartz.Slow", Status = JobStatus.Running, Worker = Environment.MachineName,
                ScheduledFor = DateTimeOffset.UtcNow, StartedAt = DateTimeOffset.UtcNow, Attempts = 1
            });
        }
        finally
        {
            await first.StopAsync(keepFile: true);
        }

        await using var second = await StartAsync(file);
        var job = (await second.Jobs.GetAsync(id))!;
        Assert.Equal(JobStatus.Failed, job.Summary.Status);
        Assert.Contains("stopped", job.Summary.Error);
    }

    [Fact]
    public async Task Old_history_is_pruned()
    {
        var history = _host.Services.GetRequiredService<IRunHistoryStore>();
        await history.SaveAsync(new RunRecord { Id = "old", Provider = "quartz", Function = "x", CreatedAt = DateTimeOffset.UtcNow.AddDays(-31) });
        await history.SaveAsync(new RunRecord { Id = "new", Provider = "quartz", Function = "x" });

        // The host's own cleanup may get to it first, so check what is left rather than the count.
        await history.PruneAsync(DateTimeOffset.UtcNow.AddDays(-30));
        Assert.Null(await history.FindAsync("quartz", "old"));
        Assert.NotNull(await history.FindAsync("quartz", "new"));
    }
}

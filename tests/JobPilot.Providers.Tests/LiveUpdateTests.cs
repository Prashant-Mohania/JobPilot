using System.Collections.Concurrent;
using global::Hangfire;
using global::Hangfire.InMemory;
using JobPilot.Access;
using JobPilot.Jobs;
using JobPilot.Live;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quartz;

namespace JobPilot.Providers.Tests;

/// <summary>Runs only where JOBPILOT_TEST_REDIS holds a Redis connection string, as in CI.</summary>
public sealed class RedisFactAttribute : FactAttribute
{
    public static readonly string? Connection = Environment.GetEnvironmentVariable("JOBPILOT_TEST_REDIS");

    public RedisFactAttribute()
    {
        if (string.IsNullOrEmpty(Connection))
        {
            Skip = "Set JOBPILOT_TEST_REDIS to run this test.";
        }
    }
}

public sealed class LiveUpdateTests
{
    [Fact]
    public async Task Quartz_reports_runs_and_schedule_changes()
    {
        await using var host = await ProviderHost.StartAsync(
            services =>
            {
                services.AddQuartz(q => q.SchedulerName = "live-updates");
                services.AddQuartzHostedService();
            },
            jobPilot => jobPilot.AddQuartzProvider());
        var seen = Watch(host.Services);

        // Straight through Quartz, the way application code does it, so JobPilot has only Quartz to tell it.
        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
        var trigger = TriggerBuilder.Create().WithIdentity("yearly").WithCronSchedule("0 0 0 1 1 ?").Build();
        await scheduler.ScheduleJob(JobBuilder.Create<QuartzOkJob>().WithIdentity("live").Build(), trigger);
        var added = await WaitForAsync(seen, c => c.Recurring is not null);
        Assert.Equal(("Quartz.Ok", "0 0 0 1 1 *", true), (added.Recurring!.Function, added.Recurring.Cron, added.Recurring.IsEnabled));

        seen.Clear();
        await scheduler.PauseTrigger(trigger.Key);
        await WaitForAsync(seen, c => c.Recurring is { IsEnabled: false });

        seen.Clear();
        await scheduler.TriggerJob(new JobKey("live"));
        await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        await Task.Delay(300);
        AssertCountsAddUp(seen);

        seen.Clear();
        var id = await host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok", Description = "now", ArgumentsJson = "{\"secret\":\"s3cr3t\"}" });
        var done = await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        Assert.Equal((id, "Quartz.Ok", "now", true), (done.Job!.Id, done.Job.Function, done.Job.Description, done.InJobList));
        Assert.NotNull(done.Job.FinishedAt);
        Assert.Equal([JobStatus.Scheduled, JobStatus.Running, JobStatus.Succeeded], seen.Where(c => c.Job?.Id == id).Select(c => c.Job!.Status));
        Assert.DoesNotContain("s3cr3t", System.Text.Json.JsonSerializer.Serialize(seen));
        AssertCountsAddUp(seen);

        seen.Clear();
        await scheduler.UnscheduleJob(trigger.Key);
        await WaitForAsync(seen, c => c is { Removed: true, Recurring: not null });

        seen.Clear();
        await scheduler.Standby();
        await WaitForAsync(seen, c => c.Host is { State: HostState.Stopped });
    }

    [Fact]
    public async Task Quartz_jobs_that_start_before_they_are_announced_leave_nothing_behind()
    {
        await using var host = await ProviderHost.StartAsync(
            services =>
            {
                services.AddQuartz(q =>
                {
                    q.SchedulerName = "live-updates-late";
                    q.AddSchedulerListener<LateListener>(); // called before JobPilot's
                });
                services.AddQuartzHostedService();
            },
            jobPilot => jobPilot.AddQuartzProvider());
        var seen = Watch(host.Services);

        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
        await scheduler.ScheduleJob(JobBuilder.Create<QuartzOkJob>().WithIdentity("late").Build(), TriggerBuilder.Create().StartNow().Build());
        await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        await Task.Delay(1500);

        AssertCountsAddUp(seen);
        Assert.Equal(JobStatus.Succeeded, Assert.Single(seen.Where(c => c.Job is not null).GroupBy(c => c.Job!.Id)).Last().Job!.Status);
    }

    private sealed class LateListener : global::Quartz.Listener.SchedulerListenerSupport
    {
        public override Task JobScheduled(ITrigger trigger, CancellationToken cancellationToken = default) => Task.Delay(500, cancellationToken);
    }

    [Fact]
    public async Task Hangfire_reports_every_state_of_its_own_storage_only()
    {
        await using var host = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        await using var other = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        var (seen, seenByOther) = (Watch(host.Services), Watch(other.Services));

        var id = host.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.OkAsync(CancellationToken.None));
        var done = await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        Assert.Equal([JobStatus.Queued, JobStatus.Running, JobStatus.Succeeded], seen.Select(c => c.Job!.Status));
        AssertCountsAddUp(seen);
        Assert.Empty(seenByOther);

        // The report must say what a page would read from the storage.
        var stored = (await host.WaitForAsync(id, JobStatus.Succeeded)).Summary;
        Assert.Equal((stored.Id, stored.Function, stored.Attempts, stored.MaxAttempts), (done.Job!.Id, done.Job.Function, done.Job.Attempts, done.Job.MaxAttempts));
        Assert.True((stored.FinishedAt - done.Job.FinishedAt)!.Value.Duration() < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Hangfire_reports_which_recurring_job_a_run_belongs_to()
    {
        await using var host = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        var seen = Watch(host.Services);
        var id = await host.Recurring.CreateAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 0 1 1 *" });
        await host.Recurring.TriggerAsync(id);
        await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        Assert.All(seen, c => Assert.Equal(id, c.Job!.RecurringId));
    }

    [Fact]
    public async Task A_change_made_in_JobPilot_is_reported_without_the_scheduler()
    {
        await using var host = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        var seen = Watch(host.Services);
        var jobs = await host.SignInAsync(BuiltInRoles.AdminId);
        await jobs.CreateRecurringAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 0 1 1 *" }); // Hangfire doesn't report this
        var added = await WaitForAsync(seen, c => c.Recurring is not null);
        Assert.Equal(("Hangfire.Ok", true), (added.Recurring!.Function, added.IsNew));

        await jobs.DeleteRecurringAsync(added.Recurring.Id);
        await WaitForAsync(seen, c => c is { Removed: true, Recurring: not null });
    }

    [Fact]
    public async Task A_Quartz_worker_records_its_runs_for_the_dashboard()
    {
        var file = Path.Combine(Path.GetTempPath(), $"jobpilot-worker-{Guid.NewGuid():N}.db");
        await using var dashboard = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider(), file); // creates the tables
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        builder.Services.AddQuartz(q =>
        {
            q.SchedulerName = "live-worker";
            q.ScheduleJob<QuartzOkJob>(t => t.StartNow());
        });
        builder.Services.AddQuartzHostedService();
        builder.Services.AddJobPilotWorker().UseSqliteStorage($"Data Source={file}").AddQuartzProvider();
        using var worker = builder.Build();
        await worker.StartAsync();

        var history = dashboard.Services.GetRequiredService<IRunHistoryStore>();
        var succeeded = 0;
        for (var i = 0; i < 100 && succeeded == 0; i++)
        {
            await Task.Delay(50);
            succeeded = (await history.CountByStatusAsync("quartz", null, null)).GetValueOrDefault(JobStatus.Succeeded);
        }

        Assert.Equal(1, succeeded);
        await worker.StopAsync();
    }

    [RedisFact]
    public async Task A_job_on_a_worker_server_updates_the_dashboard_server()
    {
        var channel = "jobpilot-test:" + Guid.NewGuid();
        await using var dashboard = await ProviderHost.StartAsync(AddHangfire,
            jobPilot => jobPilot.AddHangfireProvider().UseRedisLiveUpdates(RedisFactAttribute.Connection!, o => o.ChannelName = channel));
        using var worker = await StartWorkerAsync(RedisFactAttribute.Connection!, channel);
        var seen = Watch(dashboard.Services);

        // Subscribing takes a moment, so keep enqueueing until one arrives.
        for (var i = 0; i < 50 && seen.IsEmpty; i++)
        {
            worker.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.OkAsync(CancellationToken.None));
            await Task.Delay(200);
        }

        var arrived = await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Succeeded });
        Assert.Equal(("hangfire", "Hangfire.Ok"), (arrived.Provider, arrived.Job!.Function));

        // The error itself stays on the server that has it.
        worker.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.Fail());
        var failed = await WaitForAsync(seen, c => c.Job is { Status: JobStatus.Failed });
        Assert.Contains("on another server", failed.Job!.Error);
        await worker.StopAsync();
    }

    [Fact]
    public async Task Jobs_run_when_Redis_is_down()
    {
        using var worker = await StartWorkerAsync("localhost:1,connectTimeout=300", "unused").WaitAsync(TimeSpan.FromSeconds(10));
        var seen = Watch(worker.Services);
        worker.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.OkAsync(CancellationToken.None));
        await WaitForAsync(seen, c => c.Job is not null);
        for (var i = 0; i < 100 && worker.Services.GetRequiredService<JobStorage>().GetMonitoringApi().SucceededListCount() == 0; i++)
        {
            await Task.Delay(100);
        }

        Assert.Equal(1, worker.Services.GetRequiredService<JobStorage>().GetMonitoringApi().SucceededListCount());
        await worker.StopAsync().WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static async Task<IHost> StartWorkerAsync(string redis, string channel)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        AddHangfire(builder.Services);
        builder.Services.AddJobPilotWorker().AddHangfireProvider().UseRedisLiveUpdates(redis, o => o.ChannelName = channel);
        var host = builder.Build();
        await host.StartAsync();
        return host;
    }

    private static void AddHangfire(IServiceCollection services)
    {
        services.AddHangfire(c => c.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UseInMemoryStorage());
        services.AddHangfireServer(o => o.WorkerCount = 1);
    }

    private static ConcurrentQueue<JobChange> Watch(IServiceProvider services)
    {
        var seen = new ConcurrentQueue<JobChange>();
        services.GetRequiredService<JobChangeMonitor>().Subscribe(changes => changes.ToList().ForEach(seen.Enqueue));
        return seen;
    }

    private static async Task<JobChange> WaitForAsync(ConcurrentQueue<JobChange> seen, Func<JobChange, bool> wanted)
    {
        for (var i = 0; i < 100 && !seen.Any(wanted); i++)
        {
            await Task.Delay(50);
        }

        Assert.Contains(seen, c => wanted(c));
        return seen.First(wanted);
    }

    /// <summary>Each change must start from the status the one before it ended with, or the counts on open pages drift.</summary>
    private static void AssertCountsAddUp(IEnumerable<JobChange> changes)
    {
        foreach (var job in changes.Where(c => c.Job is not null).GroupBy(c => c.Job!.Id))
        {
            JobStatus? last = null;
            foreach (var change in job)
            {
                Assert.Equal((last is null, last), (change.IsNew, change.PreviousStatus));
                last = change.Removed ? null : change.Job!.Status;
            }
        }
    }
}

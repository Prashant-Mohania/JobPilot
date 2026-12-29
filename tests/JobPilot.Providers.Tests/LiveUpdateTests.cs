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
        await WaitForAsync(seen, JobChangeKinds.Recurring);

        seen.Clear();
        await scheduler.PauseTrigger(trigger.Key);
        await WaitForAsync(seen, JobChangeKinds.Recurring);

        seen.Clear();
        await host.WaitForAsync(await host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Quartz.Ok" }), JobStatus.Succeeded);
        await WaitForAsync(seen, JobChangeKinds.Jobs);

        seen.Clear();
        await scheduler.Standby();
        await WaitForAsync(seen, JobChangeKinds.Host);
    }

    [Fact]
    public async Task Hangfire_reports_state_changes_of_its_own_storage_only()
    {
        await using var host = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        await using var other = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        var (seen, seenByOther) = (Watch(host.Services), Watch(other.Services));

        host.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.OkAsync(CancellationToken.None));
        await WaitForAsync(seen, JobChangeKinds.Jobs);
        Assert.Empty(seenByOther);
    }

    [Fact]
    public async Task A_change_made_in_JobPilot_is_reported_without_the_scheduler()
    {
        await using var host = await ProviderHost.StartAsync(AddHangfire, jobPilot => jobPilot.AddHangfireProvider());
        var seen = Watch(host.Services);
        var jobs = await host.SignInAsync(BuiltInRoles.AdminId);
        await jobs.CreateRecurringAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 0 1 1 *" }); // Hangfire doesn't report this
        await WaitForAsync(seen, JobChangeKinds.Recurring);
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

        Assert.Contains(seen, c => c.Provider == "hangfire" && c.Kinds.HasFlag(JobChangeKinds.Jobs));
        await worker.StopAsync();
    }

    [Fact]
    public async Task Jobs_run_when_Redis_is_down()
    {
        using var worker = await StartWorkerAsync("localhost:1,connectTimeout=300", "unused").WaitAsync(TimeSpan.FromSeconds(10));
        var seen = Watch(worker.Services);
        worker.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<HangfireJobs>(j => j.OkAsync(CancellationToken.None));
        await WaitForAsync(seen, JobChangeKinds.Jobs);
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
        services.GetRequiredService<JobChangeMonitor>().Subscribe(seen.Enqueue);
        return seen;
    }

    private static async Task WaitForAsync(ConcurrentQueue<JobChange> seen, JobChangeKinds kind)
    {
        for (var i = 0; i < 100 && !seen.Any(c => c.Kinds.HasFlag(kind)); i++)
        {
            await Task.Delay(50);
        }

        Assert.Contains(seen, c => c.Kinds.HasFlag(kind));
    }
}

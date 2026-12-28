using global::Hangfire;
using global::Hangfire.InMemory;
using JobPilot.Access;
using JobPilot.Hangfire;
using JobPilot.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Cron = JobPilot.Jobs.Cron;

namespace JobPilot.Providers.Tests;

public sealed record Order(string Customer, decimal Total);

public sealed class HangfireJobs
{
    [JobGroup("grp_hangfire", "Hangfire tests")]
    [JobFunction("Hangfire.Ok")]
    public Task OkAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [JobFunction("Hangfire.Order")]
    public void Process(Order order, int times = 1)
    {
        if (order.Customer != "ACME" || order.Total != 12.5m || times != 1)
        {
            throw new InvalidOperationException($"Wrong arguments: {order} x{times}");
        }
    }

    [AutomaticRetry(Attempts = 0)]
    [JobFunction("Hangfire.Fail")]
    public void Fail() => throw new InvalidOperationException("boom");

    [JobFunction("Hangfire.Slow")]
    public Task SlowAsync(CancellationToken cancellationToken) => Task.Delay(TimeSpan.FromMinutes(2), cancellationToken);

    public void FromHost(string name)
    {
    }
}

public sealed class HangfireProviderTests : IAsyncLifetime
{
    private static readonly string HostFunction = $"{typeof(HangfireJobs).FullName}.{nameof(HangfireJobs.FromHost)}";

    private ProviderHost _host = default!;

    public async Task InitializeAsync()
    {
        _host = await ProviderHost.StartAsync(
            services =>
            {
                services.AddHangfire(c => c.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UseInMemoryStorage());
                services.AddHangfireServer(o =>
                {
                    o.SchedulePollingInterval = TimeSpan.FromMilliseconds(200);
                    o.CancellationCheckInterval = TimeSpan.FromMilliseconds(200);
                    o.WorkerCount = 4;
                });
            },
            jobPilot => jobPilot.AddHangfireProvider());
        _host.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<HangfireJobs>("host-weekly", j => j.FromHost("x"), "0 9 * * 1",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata") });
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Finds_marked_methods_and_methods_the_host_scheduled()
    {
        var functions = await _host.Provider.GetFeature<IFunctionCatalog>()!.GetFunctionsAsync();
        Assert.Contains(functions, f => f.Name == "Hangfire.Ok" && f.RequestExampleJson is null);
        Assert.Contains(functions, f => f.Name == HostFunction && f.RequestExampleJson == """{"name":""}""");
    }

    [Fact]
    public async Task Runs_a_job_with_typed_arguments()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest
        {
            Function = "Hangfire.Order", Description = "first", ArgumentsJson = """{"order":{"customer":"ACME","total":12.5}}"""
        });
        var job = await _host.WaitForAsync(id, JobStatus.Succeeded, JobStatus.Failed);
        Assert.Null(job.Summary.Error);
        Assert.Equal(JobStatus.Succeeded, job.Summary.Status);
        Assert.Equal("first", job.Summary.Description);
        Assert.Contains("ACME", job.ArgumentsJson);

        var again = await _host.Jobs.RetryAsync(id);
        Assert.NotEqual(id, again);
        await _host.WaitForAsync(again, JobStatus.Succeeded);
    }

    [Theory]
    [InlineData("""{"order":{"customer":"ACME"},"typo":1}""", "typo")]
    [InlineData("""{}""", "order")]
    [InlineData("""{"order":5}""", "order")]
    [InlineData("""[1]""", "object")]
    public async Task Wrong_arguments_are_refused_before_the_job_is_created(string arguments, string mentions)
    {
        var error = await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Hangfire.Order", ArgumentsJson = arguments }));
        Assert.Contains(mentions, error.Message);
    }

    [Fact]
    public async Task Shows_failures_and_counts_them()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Hangfire.Fail" });
        var job = await _host.WaitForAsync(id, JobStatus.Failed);
        Assert.Equal("boom", job.Summary.Error);
        Assert.Equal((1, 1), (job.Summary.Attempts, job.Summary.MaxAttempts));
        Assert.Contains(nameof(HangfireJobs.Fail), job.ErrorStackTrace);

        var range = TimeRange.LastHours(1, DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(1, (await _host.Statistics.GetSummaryAsync(range, null)).Counts.Failed);
        Assert.Equal(0, (await _host.Statistics.GetSummaryAsync(range, new[] { "Hangfire.Ok" })).Counts.Failed);
        Assert.Equal(1, (await _host.Statistics.GetDailyTimelineAsync(2, TimeZoneInfo.Utc, null))[^1].Failed);
        Assert.Equal(id, Assert.Single(await _host.Statistics.GetRecentFailuresAsync(5, null)).Id);
    }

    [Fact]
    public async Task Stops_a_running_job()
    {
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Hangfire.Slow" });
        await _host.WaitForAsync(id, JobStatus.Running);
        Assert.Equal(id, Assert.Single(await _host.Statistics.GetRunningAsync(null)).Id);
        Assert.True(await _host.Jobs.CancelAsync(id));
        await _host.WaitForAsync(id, JobStatus.Cancelled);
        Assert.False(await _host.Jobs.CancelAsync(id));
    }

    [Fact]
    public async Task Scheduled_jobs_can_be_moved_but_not_rewritten()
    {
        var at = DateTimeOffset.UtcNow.AddHours(3);
        var id = await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Hangfire.Ok", RunAt = at });
        await _host.Jobs.UpdateAsync(id, new OneTimeJobRequest { Function = "Hangfire.Ok", RunAt = at.AddHours(1) });
        var job = Assert.Single((await _host.Jobs.QueryAsync(new JobQuery { Status = JobStatus.Scheduled })).Items);
        Assert.Equal(at.AddHours(1).ToUnixTimeSeconds(), job.ScheduledFor!.Value.ToUnixTimeSeconds());
        await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            _host.Jobs.UpdateAsync(id, new OneTimeJobRequest { Function = "Hangfire.Fail", RunAt = at }));

        Assert.Equal(1, await _host.Jobs.DeleteAsync(new[] { id }));
        Assert.Equal(JobStatus.Cancelled, (await _host.Jobs.GetAsync(id))!.Summary.Status);
    }

    [Fact]
    public async Task Recurring_jobs_can_be_created_changed_run_now_and_deleted()
    {
        var id = await _host.Recurring.CreateAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 3 * * 1-5", Description = "Nightly sync" });
        Assert.Equal("Nightly sync", id);
        await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            _host.Recurring.CreateAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 3 * * *", Description = id }));

        await _host.Recurring.UpdateAsync(id, new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 30 4 * * *", Description = id });
        var job = (await _host.Recurring.GetAsync(id))!;
        Assert.Equal("0 30 4 * * *", job.Summary.Cron);
        Assert.Equal(Cron.NextOne("0 30 4 * * *", DateTimeOffset.UtcNow, TimeZoneInfo.Utc), job.Summary.NextRunAt);

        await _host.Recurring.TriggerAsync(id);
        var run = await _host.WaitForRunAsync(id, JobStatus.Succeeded);
        Assert.Equal("Hangfire.Ok", await _host.Recurring.GetRunFunctionAsync(run.Id));
        Assert.Equal(new[] { JobStatus.Succeeded }, (await _host.Recurring.GetAsync(id))!.Summary.RecentStatuses);
        Assert.Equal("recurring:" + id, (await _host.Jobs.GetAsync(run.Id))!.Summary.ParentId);

        await _host.Recurring.DeleteAsync(id);
        Assert.Null(await _host.Recurring.GetAsync(id));
    }

    [Fact]
    public async Task Shows_five_field_schedules_from_code_in_their_own_time_zone()
    {
        var job = (await _host.Recurring.GetAsync("host-weekly"))!.Summary;
        Assert.Equal((HostFunction, "0 0 9 * * 1", "Asia/Kolkata"), (job.Function, job.Cron, job.TimeZoneId));
        Assert.Equal(Cron.NextOne(job.Cron, DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")), job.NextRunAt);
        Assert.Contains(await _host.Statistics.GetUpcomingAsync(5, null), u => u.At == job.NextRunAt);
    }

    [Theory]
    [InlineData("*/10 * * * *", "0 */10 * * * *")]
    [InlineData("15 */10 * * * *", "15 */10 * * * *")]
    [InlineData("0 0 L * *", null)]
    [InlineData("@daily", null)]
    public void Reads_Hangfire_cron(string hangfire, string? expected)
    {
        Assert.Equal(expected is not null, HangfireJobProvider.TryFromHangfire(hangfire, out var cron));
        Assert.Equal(expected, cron);
    }

    [Fact]
    public async Task What_Hangfire_cannot_do_is_refused()
    {
        var service = await _host.SignInAsync(BuiltInRoles.AdminId);
        await Assert.ThrowsAsync<NotSupportedByProviderException>(() => service.SetRecurringEnabledAsync("host-weekly", false));
        await Assert.ThrowsAsync<NotSupportedByProviderException>(() => service.GetHostStatusAsync());
        await Assert.ThrowsAsync<NotSupportedByProviderException>(() => service.QueryChainsAsync(new ChainQuery()));
        await Assert.ThrowsAsync<NotSupportedByProviderException>(() =>
            service.CreateRecurringAsync(new RecurringJobRequest { Function = "Hangfire.Ok", Cron = "0 0 3 * * *", IsEnabled = false }));
    }

    [Fact]
    public async Task Group_scoped_users_only_see_and_run_their_own_jobs()
    {
        await _host.WaitForAsync(await _host.Jobs.CreateAsync(new OneTimeJobRequest { Function = "Hangfire.Fail" }), JobStatus.Failed);
        var service = await _host.SignInAsync(BuiltInRoles.OperatorId, "grp_hangfire");

        Assert.Equal("Hangfire.Ok", Assert.Single(await service.GetFunctionsAsync()).Name);
        Assert.Empty((await service.QueryJobsAsync(new JobQuery())).Items);
        Assert.Empty((await service.QueryRecurringAsync(new RecurringJobQuery())).Items);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateJobAsync(new OneTimeJobRequest { Function = "Hangfire.Fail" }));
    }
}

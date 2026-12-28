using System.Security.Claims;
using JobPilot.Access;
using JobPilot.Jobs;
using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace JobPilot.Providers.Tests;

/// <summary>A real host: JobPilot on a throwaway SQLite file plus a real scheduler.</summary>
public sealed class ProviderHost : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly string _file;

    private ProviderHost(IHost host, string file)
    {
        _host = host;
        _file = file;
    }

    public IServiceProvider Services => _host.Services;

    public IJobProvider Provider => Services.GetRequiredService<IJobProvider>();

    public IOneTimeJobs Jobs => Provider.GetFeature<IOneTimeJobs>()!;

    public IRecurringJobs Recurring => Provider.GetFeature<IRecurringJobs>()!;

    public IJobStatistics Statistics => Provider.GetFeature<IJobStatistics>()!;

    public static async Task<ProviderHost> StartAsync(Action<IServiceCollection> scheduler, Action<JobPilotBuilder> provider, string? file = null)
    {
        file ??= Path.Combine(Path.GetTempPath(), $"jobpilot-providers-{Guid.NewGuid():N}.db");
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        // Quartz 3 keeps the first host's logger factory in a static field, so tests share one that is never disposed.
        builder.Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        scheduler(builder.Services);
        provider(builder.Services.AddJobPilotCore().UseSqliteStorage($"Data Source={file}"));
        builder.Services.AddSingleton<TestPrincipal>();
        builder.Services.AddSingleton<IJobPilotPrincipalAccessor>(sp => sp.GetRequiredService<TestPrincipal>());
        var host = builder.Build();
        await host.StartAsync();
        return new ProviderHost(host, file);
    }

    /// <summary>The secured service the dashboard and API use, signed in as a user with this role.</summary>
    public async Task<JobService> SignInAsync(string roleId, params string[] groups)
    {
        var name = "user-" + Guid.NewGuid().ToString("N");
        var user = new JobPilotUser
        {
            Username = name, NormalizedUsername = JobPilotUser.Normalize(name), DisplayName = name, RoleId = roleId,
            AllGroups = groups.Length == 0, GroupIds = groups.ToList()
        };
        var scope = Services.CreateScope().ServiceProvider;
        await scope.GetRequiredService<IUserStore>().AddAsync(user);
        Services.GetRequiredService<TestPrincipal>().Current = AccountService.CreatePrincipal(user);
        return scope.GetRequiredService<JobService>();
    }

    public async Task<JobDetail> WaitForAsync(string id, params JobStatus[] statuses)
    {
        JobDetail? job = null;
        for (var i = 0; i < 200; i++)
        {
            job = await Jobs.GetAsync(id);
            if (job is not null && statuses.Contains(job.Summary.Status))
            {
                return job;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Job {id} is {job?.Summary.Status.ToString() ?? "missing"}, expected {string.Join(" or ", statuses)}.");
    }

    public async Task<RecurringRun> WaitForRunAsync(string recurringId, params JobStatus[] statuses)
    {
        for (var i = 0; i < 200; i++)
        {
            var runs = await Recurring.QueryRunsAsync(recurringId, new RunQuery());
            if (runs.Items.FirstOrDefault(r => statuses.Contains(r.Status)) is { } run)
            {
                return run;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Recurring job {recurringId} never had a run with status {string.Join(" or ", statuses)}.");
    }

    /// <summary>Stops the host. The file stays when <paramref name="keepFile"/> is set, for restart tests.</summary>
    public async Task<string> StopAsync(bool keepFile)
    {
        await _host.StopAsync();
        _host.Dispose();
        SqliteConnection.ClearAllPools();
        if (!keepFile)
        {
            File.Delete(_file);
        }

        return _file;
    }

    public async ValueTask DisposeAsync() => await StopAsync(keepFile: false);

    private sealed class TestPrincipal : IJobPilotPrincipalAccessor
    {
        public ClaimsPrincipal? Current { get; set; }

        public Task<ClaimsPrincipal?> GetPrincipalAsync() => Task.FromResult(Current);
    }
}

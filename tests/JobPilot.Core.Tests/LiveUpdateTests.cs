using System.Collections.Concurrent;
using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Core.Tests;

public sealed class LiveUpdateTests
{
    private static readonly TimeSpan Settle = JobChangeMonitor.GroupingWindow * 3;

    [Fact]
    public async Task A_burst_of_reports_reaches_pages_and_other_servers_once()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        for (var i = 0; i < 100; i++)
        {
            app.Feed.Report(i % 2 == 0 ? JobChangeKinds.Jobs : JobChangeKinds.Recurring);
        }

        await Task.Delay(Settle);
        var expected = new JobChange("fake", JobChangeKinds.Jobs | JobChangeKinds.Recurring);
        Assert.Equal(expected, Assert.Single(app.Seen));
        Assert.Equal(expected, Assert.Single(app.Channel.Sent));
    }

    [Fact]
    public async Task A_change_right_after_startup_is_not_missed()
    {
        var provider = new FeedProvider();
        await using var app = await App.StartAsync(provider, started: () => provider.Report(JobChangeKinds.Jobs));
        await Task.Delay(Settle);
        Assert.Single(app.Seen);
    }

    [Fact]
    public async Task A_change_from_another_server_reaches_pages_and_is_not_sent_back()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        app.Channel.Receive(new JobChange("fake", JobChangeKinds.Jobs));
        app.Channel.Receive(new JobChange("not-installed-here", JobChangeKinds.Jobs));
        app.Channel.Receive(new JobChange("fake", (JobChangeKinds)64));

        await Task.Delay(Settle);
        Assert.Equal(new JobChange("fake", JobChangeKinds.Jobs), Assert.Single(app.Seen));
        Assert.Empty(app.Channel.Sent);
    }

    [Fact]
    public async Task A_broken_channel_does_not_stop_updates_on_this_server()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        app.Channel.Broken = true;
        app.Feed.Report(JobChangeKinds.Jobs);
        await Task.Delay(Settle);
        app.Feed.Report(JobChangeKinds.Jobs);
        await Task.Delay(Settle);
        Assert.Equal(2, app.Seen.Count);
    }

    [Fact]
    public async Task Turned_off_live_updates_refresh_nothing_but_still_tell_other_servers()
    {
        await using var app = await App.StartAsync(new FeedProvider(), o => o.LiveUpdates.Enabled = false);
        app.Feed.Report(JobChangeKinds.Jobs);
        await Task.Delay(Settle);
        Assert.Empty(app.Seen);
        Assert.Single(app.Channel.Sent);
    }

    [Fact]
    public async Task A_missed_change_is_found_by_the_safety_check()
    {
        await using var app = await App.StartAsync(new FeedProvider(), o =>
        {
            o.LiveUpdates.PollInterval = TimeSpan.FromHours(1);
            o.LiveUpdates.SafetyCheckInterval = TimeSpan.FromMilliseconds(500);
        });
        await WaitUntilAsync(() => app.Provider.Checks > 0);
        app.Provider.Token = "moved";
        await WaitUntilAsync(() => !app.Seen.IsEmpty);
        Assert.Equal(new JobChange("fake", JobChangeKinds.All), app.Seen.First());
    }

    [Fact]
    public async Task Only_providers_that_report_changes_are_checked_rarely()
    {
        await using var reporting = await App.StartAsync(new FeedProvider());
        await using var silent = await App.StartAsync(new SilentProvider());
        Assert.Equal(TimeSpan.FromSeconds(30), reporting.Monitor.CheckIntervalOf(reporting.Provider));
        Assert.Equal(TimeSpan.FromSeconds(3), silent.Monitor.CheckIntervalOf(silent.Provider));
    }

    [Fact]
    public async Task Nothing_is_checked_while_no_dashboard_is_open()
    {
        await using var app = await App.StartAsync(new SilentProvider(), o => o.LiveUpdates.PollInterval = TimeSpan.FromMilliseconds(500), subscribe: false);
        await Task.Delay(1200);
        Assert.Equal(0, app.Provider.Checks);
    }

    [Fact]
    public async Task Only_today_is_counted_again()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var cache = new PastDayCache(memory);
        var counted = 0;
        Task<IReadOnlyList<TimelineBucket>> Load(params string[]? allowed) => cache.GetDaysAsync("fake", 14, TimeZoneInfo.Utc, allowed, day =>
        {
            counted++;
            return Task.FromResult(new TimelineBucket(day.From, counted, 0, 0));
        });

        var first = await Load(null);
        Assert.Equal((14, 14), (first.Count, counted));
        var second = await Load(null);
        Assert.Equal(15, counted);
        Assert.Equal(first.Take(13), second.Take(13));

        await Load("Some.Function"); // someone who sees fewer jobs never gets another person's numbers
        Assert.Equal(29, counted);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }

        Assert.True(condition());
    }

    private sealed class App : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        private App(ServiceProvider services, SilentProvider provider)
        {
            _services = services;
            Provider = provider;
        }

        public SilentProvider Provider { get; }
        public FeedProvider Feed => (FeedProvider)Provider;
        public ConcurrentQueue<JobChange> Seen { get; } = new();
        public JobChangeMonitor Monitor => _services.GetRequiredService<JobChangeMonitor>();
        public FakeChannel Channel => (FakeChannel)_services.GetRequiredService<IJobChangeChannel>();

        public static async Task<App> StartAsync(SilentProvider provider, Action<JobPilotOptions>? configure = null, bool subscribe = true,
            Action? started = null)
        {
            var services = new ServiceCollection();
            services.AddJobPilotWorker();
            services.AddSingleton<IJobProvider>(provider);
            services.AddSingleton<IJobChangeChannel, FakeChannel>();
            services.Configure<JobPilotOptions>(o => configure?.Invoke(o));
            var app = new App(services.BuildServiceProvider(), provider);
            if (subscribe)
            {
                app.Monitor.Subscribe(app.Seen.Enqueue);
            }

            await app.Monitor.StartAsync(CancellationToken.None);
            started?.Invoke();
            await app.Channel.Listening.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return app;
        }

        public async ValueTask DisposeAsync()
        {
            await Monitor.StopAsync(CancellationToken.None);
            await _services.DisposeAsync();
        }
    }

    private sealed class FakeChannel : IJobChangeChannel
    {
        public TaskCompletionSource Listening { get; } = new();
        public ConcurrentQueue<JobChange> Sent { get; } = new();
        public Action<JobChange> Receive { get; private set; } = _ => { };
        public bool Broken { get; set; }

        public Task SendAsync(JobChange change, CancellationToken cancellationToken)
        {
            if (Broken)
            {
                throw new InvalidOperationException("down");
            }

            Sent.Enqueue(change);
            return Task.CompletedTask;
        }

        public Task ListenAsync(Action<JobChange> received, CancellationToken cancellationToken)
        {
            Receive = received;
            Listening.SetResult();
            return Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private class SilentProvider : IJobProvider, IJobStatistics
    {
        public string Token { get; set; } = "start";
        public int Checks { get; private set; }
        public ProviderDescriptor Descriptor { get; } = new("fake", "Fake", "1", ProviderCapabilities.Statistics, TimeZoneInfo.Utc);

        public TFeature? GetFeature<TFeature>() where TFeature : class => this as TFeature;

        public Task<string> GetChangeTokenAsync(CancellationToken cancellationToken = default)
        {
            Checks++;
            return Task.FromResult(Token);
        }

        public Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StatsSummary> GetSummaryAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<JobSummary>> GetRunningAsync(IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FeedProvider : SilentProvider, IJobChangeFeed
    {
        public event Action<JobChangeKinds>? Changed;

        public void Report(JobChangeKinds kinds) => Changed!.Invoke(kinds);
    }
}

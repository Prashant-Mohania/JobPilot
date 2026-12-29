using System.Collections.Concurrent;
using JobPilot.Access;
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
    public async Task A_burst_of_reports_reaches_pages_and_other_servers_together_and_in_order()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        for (var i = 0; i < 100; i++)
        {
            app.Feed.Report(Job(i));
        }

        await SettledAsync(() => !app.Seen.IsEmpty && !app.Channel.Sent.IsEmpty);
        var expected = Enumerable.Range(0, 100).Select(i => i.ToString()).ToList();
        Assert.Equal(expected, Assert.Single(app.Seen).Select(c => c.Job!.Id));
        Assert.Equal(expected, Assert.Single(app.Channel.Sent).Select(c => c.Job!.Id));
        Assert.All(app.Seen.Single(), c => Assert.Equal("fake", c.Provider));
        Assert.All(app.Seen.Single(), c => Assert.InRange(DateTimeOffset.UtcNow - c.At, TimeSpan.Zero, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task A_change_right_after_startup_is_not_missed()
    {
        var provider = new FeedProvider();
        await using var app = await App.StartAsync(provider, started: () => provider.Report(Job(1)));
        await SettledAsync(() => !app.Seen.IsEmpty);
        Assert.Single(app.Seen);
    }

    [Fact]
    public async Task A_change_from_another_server_reaches_pages_and_is_not_sent_back()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        app.Channel.Receive([Job(1) with { Provider = "fake" }, Job(2) with { Provider = "not-installed-here" }]);

        await SettledAsync(() => !app.Seen.IsEmpty);
        Assert.Equal("1", Assert.Single(Assert.Single(app.Seen)).Job!.Id);
        Assert.Empty(app.Channel.Sent);
    }

    [Fact]
    public async Task A_broken_channel_does_not_stop_this_servers_pages()
    {
        await using var app = await App.StartAsync(new FeedProvider());
        app.Channel.Broken = true;
        app.Feed.Report(Job(1));
        await SettledAsync(() => !app.Seen.IsEmpty);
        app.Feed.Report(Job(2));
        await SettledAsync(() => app.Seen.Count > 1);
        Assert.Equal(2, app.Seen.Count);
    }

    [Fact]
    public async Task Turned_off_live_updates_refresh_nothing_but_still_tell_other_servers()
    {
        await using var app = await App.StartAsync(new FeedProvider(), o => o.LiveUpdates.Enabled = false);
        app.Feed.Report(Job(1));
        await SettledAsync(() => !app.Channel.Sent.IsEmpty);
        Assert.Empty(app.Seen);
        Assert.Single(app.Channel.Sent);
    }

    [Fact]
    public async Task Changed_access_reaches_open_pages_and_other_servers_even_with_live_updates_off()
    {
        await using var host = await TestHost.StartAsync();
        var monitor = host.Services.GetRequiredService<JobChangeMonitor>();
        var seen = new ConcurrentQueue<JobChange>();
        using var _ = monitor.Subscribe(changes => changes.ToList().ForEach(seen.Enqueue));
        await monitor.StartAsync(CancellationToken.None);
        var resolver = host.Services.GetRequiredService<IAccessResolver>();
        resolver.Invalidate("someone");
        resolver.InvalidateAll();
        resolver.Drop("quiet"); // what a change made on another server does here: it isn't sent on

        await SettledAsync(() => seen.Count > 1);
        Assert.Equal(["someone", "*"], seen.Select(c => c.AccessOf));
        await monitor.StopAsync(CancellationToken.None);
    }

    /// <summary>Waits for what should arrive, however busy the machine is, and then long enough for anything that shouldn't.</summary>
    private static async Task SettledAsync(Func<bool> arrived)
    {
        for (var i = 0; i < 200 && !arrived(); i++)
        {
            await Task.Delay(50);
        }

        await Task.Delay(Settle);
    }

    private static JobChange Job(int id) => new() { Job = JobChange.RemovedJob(id.ToString()) with { Function = "F" }, InJobList = true };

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

    private sealed class App : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        private App(ServiceProvider services, FeedProvider provider)
        {
            _services = services;
            Provider = provider;
        }

        public FeedProvider Provider { get; }
        public FeedProvider Feed => Provider;
        public ConcurrentQueue<IReadOnlyList<JobChange>> Seen { get; } = new();
        public JobChangeMonitor Monitor => _services.GetRequiredService<JobChangeMonitor>();
        public FakeChannel Channel => (FakeChannel)_services.GetRequiredService<IJobChangeChannel>();

        public static async Task<App> StartAsync(FeedProvider provider, Action<JobPilotOptions>? configure = null,
            Action? started = null)
        {
            var services = new ServiceCollection();
            services.AddJobPilotWorker();
            services.AddSingleton<IJobProvider>(provider);
            services.AddSingleton<IJobChangeChannel, FakeChannel>();
            services.Configure<JobPilotOptions>(o => configure?.Invoke(o));
            var app = new App(services.BuildServiceProvider(), provider);
            app.Monitor.Subscribe(app.Seen.Enqueue);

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
        public ConcurrentQueue<IReadOnlyList<JobChange>> Sent { get; } = new();
        public Action<IReadOnlyList<JobChange>> Receive { get; private set; } = _ => { };
        public bool Broken { get; set; }

        public Task SendAsync(IReadOnlyList<JobChange> changes, CancellationToken cancellationToken)
        {
            if (Broken)
            {
                throw new InvalidOperationException("down");
            }

            Sent.Enqueue(changes);
            return Task.CompletedTask;
        }

        public Task ListenAsync(Action<IReadOnlyList<JobChange>> received, CancellationToken cancellationToken)
        {
            Receive = received;
            Listening.SetResult();
            return Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class FeedProvider : IJobProvider, IJobChangeFeed
    {
        public event Action<JobChange>? Changed;
        public ProviderDescriptor Descriptor { get; } = new("fake", "Fake", "1", ProviderCapabilities.Statistics, TimeZoneInfo.Utc);
        public TFeature? GetFeature<TFeature>() where TFeature : class => this as TFeature;
        public Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Report(JobChange change) => Changed!.Invoke(change);
    }
}

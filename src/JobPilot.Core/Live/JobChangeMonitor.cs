using System.Threading.Channels;
using JobPilot.Jobs;
using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Live;

/// <summary>
/// Raises <see cref="Changed"/> when a scheduler's data changes, so pages refetch their own data. Changes come from the
/// scheduler itself (<see cref="IJobChangeFeed"/>), from <see cref="JobService"/>, and from other servers
/// (<see cref="IJobChangeChannel"/>). While somebody has the dashboard open it also compares each provider's change token:
/// rarely for providers that report changes, and every few seconds for those that don't.
/// </summary>
public sealed class JobChangeMonitor : BackgroundService
{
    /// <summary>Changes this close together are raised once. It also gives the scheduler time to commit what it reported.</summary>
    internal static readonly TimeSpan GroupingWindow = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ListenRetryDelay = TimeSpan.FromSeconds(10);

    private readonly IJobProviderRegistry _registry;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly IJobChangeChannel? _channel;
    private readonly ILogger<JobChangeMonitor> _logger;
    private readonly Dictionary<string, JobChangeKinds> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Channel<bool> _pendingSignal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly List<(IJobChangeFeed Feed, Action<JobChangeKinds> Handler)> _feeds = [];
    private readonly SemaphoreSlim _wake = new(0);
    private int _subscribers;
    private bool _sendFailed;

    public JobChangeMonitor(IJobProviderRegistry registry, IOptionsMonitor<JobPilotOptions> options, ILogger<JobChangeMonitor> logger,
        IEnumerable<IJobChangeChannel> channels)
    {
        _registry = registry;
        _options = options;
        _logger = logger;
        _channel = channels.LastOrDefault();
    }

    /// <summary>Raised with the provider key and what changed.</summary>
    public event Action<JobChange>? Changed;

    public IDisposable Subscribe(Action<JobChange> handler)
    {
        Changed += handler;
        if (Interlocked.Increment(ref _subscribers) == 1)
        {
            _wake.Release();
        }

        return new Subscription(this, handler);
    }

    /// <summary>Reports a change. Returns at once: grouping, sending and refreshing happen in the background.</summary>
    public void Publish(string provider, JobChangeKinds kinds)
    {
        lock (_pending)
        {
            _pending[provider] = _pending.GetValueOrDefault(provider) | kinds;
        }

        _pendingSignal.Writer.TryWrite(true);
    }

    /// <summary>How often this provider's change token is compared.</summary>
    public TimeSpan CheckIntervalOf(IJobProvider provider)
    {
        var options = _options.CurrentValue.LiveUpdates;
        var interval = provider.GetFeature<IJobChangeFeed>() is null ? options.PollInterval : options.SafetyCheckInterval;
        return interval < MinimumInterval ? MinimumInterval : interval;
    }

    /// <summary>Listens to the providers before the host counts as started, so no change after that is missed.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var provider in _registry.Providers)
        {
            if (provider.GetFeature<IJobChangeFeed>() is { } feed)
            {
                var key = provider.Descriptor.Key;
                Action<JobChangeKinds> handler = kinds => Publish(key, kinds);
                feed.Changed += handler;
                _feeds.Add((feed, handler));
            }
        }

        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _feeds.ForEach(f => f.Feed.Changed -= f.Handler);
        _feeds.Clear();
        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the host finish starting before touching the schedulers.
        await Task.Yield();
        try
        {
            await Task.WhenAll(DeliverAsync(stoppingToken), ListenAsync(stoppingToken), CheckAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task DeliverAsync(CancellationToken stoppingToken)
    {
        while (await _pendingSignal.Reader.WaitToReadAsync(stoppingToken))
        {
            await Task.Delay(GroupingWindow, stoppingToken);
            _pendingSignal.Reader.TryRead(out _);

            List<JobChange> changes;
            lock (_pending)
            {
                changes = _pending.Select(p => new JobChange(p.Key, p.Value)).ToList();
                _pending.Clear();
            }

            foreach (var change in changes)
            {
                Raise(change);
                await SendAsync(change, stoppingToken);
            }
        }
    }

    private async Task SendAsync(JobChange change, CancellationToken stoppingToken)
    {
        if (_channel is null)
        {
            return;
        }

        try
        {
            await _channel.SendAsync(change, stoppingToken);
            _sendFailed = false;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // Once per outage, not once per job.
            if (!_sendFailed)
            {
                _logger.LogWarning(ex, "Telling other servers about job changes failed. Their dashboards update more slowly until it works again.");
            }

            _sendFailed = true;
        }
    }

    private async Task ListenAsync(CancellationToken stoppingToken)
    {
        while (_channel is not null && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _channel.ListenAsync(OnReceived, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Listening for job changes on other servers failed. Trying again in {Seconds} s.", ListenRetryDelay.TotalSeconds);
            }

            await Task.Delay(ListenRetryDelay, stoppingToken);
        }
    }

    private void OnReceived(JobChange change)
    {
        // Only raised here, never sent on, so servers don't echo each other.
        if (_registry.Providers.Any(p => string.Equals(p.Descriptor.Key, change.Provider, StringComparison.OrdinalIgnoreCase)) &&
            (change.Kinds & JobChangeKinds.All) != JobChangeKinds.None)
        {
            Raise(change with { Kinds = change.Kinds & JobChangeKinds.All });
        }
    }

    private async Task CheckAsync(CancellationToken stoppingToken)
    {
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var due = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_options.CurrentValue.LiveUpdates.Enabled || Volatile.Read(ref _subscribers) == 0)
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);
                continue;
            }

            var next = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
            foreach (var provider in _registry.Providers)
            {
                if (provider.GetFeature<IJobStatistics>() is not { } stats)
                {
                    continue;
                }

                var key = provider.Descriptor.Key;
                if (due.GetValueOrDefault(key) <= DateTimeOffset.UtcNow)
                {
                    try
                    {
                        var token = await stats.GetChangeTokenAsync(stoppingToken);
                        if (tokens.TryGetValue(key, out var previous) && previous != token)
                        {
                            Raise(new JobChange(key, JobChangeKinds.All));
                        }

                        tokens[key] = token;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Checking {Provider} for changes failed.", key);
                    }

                    due[key] = DateTimeOffset.UtcNow + CheckIntervalOf(provider);
                }

                next = due[key] < next ? due[key] : next;
            }

            var wait = next - DateTimeOffset.UtcNow;
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, stoppingToken);
        }
    }

    private void Raise(JobChange change)
    {
        if (!_options.CurrentValue.LiveUpdates.Enabled || Changed is not { } changed)
        {
            return;
        }

        foreach (var handler in changed.GetInvocationList().Cast<Action<JobChange>>())
        {
            try
            {
                handler(change);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "A page failed to handle a job change.");
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private JobChangeMonitor? _owner;
        private readonly Action<JobChange> _handler;

        public Subscription(JobChangeMonitor owner, Action<JobChange> handler)
        {
            _owner = owner;
            _handler = handler;
        }

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            if (owner is null)
            {
                return;
            }

            owner.Changed -= _handler;
            Interlocked.Decrement(ref owner._subscribers);
        }
    }
}

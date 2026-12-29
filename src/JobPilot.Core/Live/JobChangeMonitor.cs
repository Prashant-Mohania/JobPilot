using System.Threading.Channels;
using JobPilot.Access;
using JobPilot.Jobs;
using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Live;

/// <summary>
/// Hands job changes to open pages, which show them without reading the database. Changes come from the scheduler itself
/// (<see cref="IJobChangeFeed"/>), from <see cref="JobService"/>, and from other servers (<see cref="IJobChangeChannel"/>).
/// </summary>
public sealed class JobChangeMonitor : BackgroundService
{
    /// <summary>Changes this close together are handed over in one go, so a busy scheduler doesn't redraw pages for every job.</summary>
    internal static readonly TimeSpan GroupingWindow = TimeSpan.FromMilliseconds(250);

    internal const int MaxPending = 20_000;
    private const int MaxPerMessage = 200;
    private static readonly TimeSpan ListenRetryDelay = TimeSpan.FromSeconds(10);

    private readonly IJobProviderRegistry _registry;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly IJobChangeChannel? _channel;
    private readonly IAccessResolver? _access;
    private readonly FunctionGroupIndex? _groups;
    private readonly ILogger<JobChangeMonitor> _logger;
    private readonly Queue<JobChange> _pending = new();
    private readonly Channel<bool> _pendingSignal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly List<(IJobChangeFeed Feed, Action<JobChange> Handler)> _feeds = [];
    private bool _overflowed;
    private bool _sendFailed;

    public JobChangeMonitor(IJobProviderRegistry registry, IOptionsMonitor<JobPilotOptions> options, ILogger<JobChangeMonitor> logger,
        IEnumerable<IJobChangeChannel> channels, IEnumerable<IAccessResolver> access, IEnumerable<FunctionGroupIndex> groups)
    {
        _registry = registry;
        _options = options;
        _logger = logger;
        _channel = channels.LastOrDefault();
        _access = access.LastOrDefault(); // servers without a dashboard have none
        _groups = groups.LastOrDefault();
    }

    private event Action<IReadOnlyList<JobChange>>? Changed;

    /// <summary>Calls <paramref name="handler"/> with every group of changes, oldest first, until the result is disposed.</summary>
    public IDisposable Subscribe(Action<IReadOnlyList<JobChange>> handler)
    {
        Changed += handler;
        return new Subscription(() => Changed -= handler);
    }

    /// <summary>Reports a change. Returns at once: handing it to pages and other servers happens in the background.</summary>
    public void Publish(JobChange change)
    {
        if (change.At == default)
        {
            change = change with { At = DateTimeOffset.UtcNow };
        }

        lock (_pending)
        {
            if (_pending.Count >= MaxPending)
            {
                _pending.Dequeue();
                _overflowed = true;
            }

            _pending.Enqueue(change);
        }

        _pendingSignal.Writer.TryWrite(true);
    }

    /// <summary>Listens to the providers before the host counts as started, so no change after that is missed.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var provider in _registry.Providers)
        {
            if (provider.GetFeature<IJobChangeFeed>() is { } feed)
            {
                var key = provider.Descriptor.Key;
                Action<JobChange> handler = change => Publish(change with { Provider = key });
                feed.Changed += handler;
                _feeds.Add((feed, handler));
            }
        }

        if (_access is not null)
        {
            _access.Invalidated += OnAccessChanged;
        }

        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _feeds.ForEach(f => f.Feed.Changed -= f.Handler);
        _feeds.Clear();
        if (_access is not null)
        {
            _access.Invalidated -= OnAccessChanged;
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await Task.WhenAll(DeliverAsync(stoppingToken), ListenAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private void OnAccessChanged(string? userOrKeyId) => Publish(new JobChange { AccessOf = userOrKeyId ?? "*" });

    private async Task DeliverAsync(CancellationToken stoppingToken)
    {
        while (await _pendingSignal.Reader.WaitToReadAsync(stoppingToken))
        {
            await Task.Delay(GroupingWindow, stoppingToken);
            _pendingSignal.Reader.TryRead(out _);

            JobChange[] changes;
            bool overflowed;
            lock (_pending)
            {
                changes = _pending.ToArray();
                _pending.Clear();
                (overflowed, _overflowed) = (_overflowed, false);
            }

            if (overflowed)
            {
                _logger.LogWarning("Jobs changed faster than JobPilot could report them. Open dashboards may miss some changes until they are reloaded.");
            }

            Raise(changes);
            foreach (var part in changes.Chunk(MaxPerMessage))
            {
                await SendAsync(part, stoppingToken);
            }
        }
    }

    private async Task SendAsync(IReadOnlyList<JobChange> changes, CancellationToken stoppingToken)
    {
        if (_channel is null)
        {
            return;
        }

        try
        {
            await _channel.SendAsync(changes, stoppingToken);
            _sendFailed = false;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // Once per outage, not once per job.
            if (!_sendFailed)
            {
                _logger.LogWarning(ex, "Telling other servers about job changes failed. Dashboards open there miss these changes until they are reloaded.");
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

    private void OnReceived(IReadOnlyList<JobChange> changes)
    {
        var now = DateTimeOffset.UtcNow;
        var known = new List<JobChange>(changes.Count);
        foreach (var change in changes)
        {
            if (change.AccessOf is { } who)
            {
                // The cached permissions are the only thing that has to change here; pages then ask for theirs again.
                _access?.Drop(who == "*" ? null : who);
                _groups?.Invalidate();
            }
            else if (!_registry.Providers.Any(p => string.Equals(p.Descriptor.Key, change.Provider, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            known.Add(change.At == default ? change with { At = now } : change);
        }

        // Only raised here, never sent on, so servers don't echo each other.
        Raise(known);
    }

    private void Raise(IReadOnlyList<JobChange> changes)
    {
        if (!_options.CurrentValue.LiveUpdates.Enabled)
        {
            changes = changes.Where(c => c.AccessOf is not null).ToList();
        }

        if (changes.Count == 0 || Changed is not { } changed)
        {
            return;
        }

        foreach (var handler in changed.GetInvocationList().Cast<Action<IReadOnlyList<JobChange>>>())
        {
            try
            {
                handler(changes);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "A page failed to handle a job change.");
            }
        }
    }

    private sealed class Subscription(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}

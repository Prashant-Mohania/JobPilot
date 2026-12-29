using JobPilot.Jobs;
using JobPilot.Live;
using JobPilot.Providers;

namespace JobPilot.Web.Live;

/// <summary>
/// The changes one open page has to show: only its own scheduler's, only functions its user may see, only what the page hasn't
/// loaded yet, and never an older state after a newer one.
/// </summary>
internal sealed class LiveFeed : IDisposable
{
    private const int MaxQueued = 20_000;
    private const int MaxRemembered = 10_000;

    private readonly string _provider;
    private readonly Func<Func<Task>, Task> _dispatch;
    private readonly Func<IReadOnlyList<JobChange>, Task> _apply;
    private readonly IDisposable _subscription;
    private readonly Queue<JobChange> _queue = new();
    private readonly Dictionary<string, DateTimeOffset> _newest = new(StringComparer.Ordinal);
    private bool _draining;
    private bool _disposed;
    private int _loading;
    private DateTimeOffset _loadedAt = DateTimeOffset.MaxValue;
    private IReadOnlyCollection<string>? _visible;

    /// <param name="dispatch">Runs work on the page's own thread, as <c>InvokeAsync</c> does.</param>
    /// <param name="apply">Shows a group of changes.</param>
    public LiveFeed(JobChangeMonitor monitor, string provider, Func<Func<Task>, Task> dispatch, Func<IReadOnlyList<JobChange>, Task> apply)
    {
        _provider = provider;
        _dispatch = dispatch;
        _apply = apply;
        _subscription = monitor.Subscribe(Enqueue);
    }

    /// <summary>Loads the page's data. Changes that arrive meanwhile are shown afterwards.</summary>
    /// <param name="load">Loads the data and returns the functions the user may see, or null for all.</param>
    public async Task LoadAsync(Func<Task<IReadOnlyCollection<string>?>> load)
    {
        var started = DateTimeOffset.UtcNow;
        _loading++;
        try
        {
            _visible = await load();
            _loadedAt = started;
        }
        finally
        {
            _loading--;
        }

        await DrainAsync();
    }

    public bool CanSee(string function) => _visible is null || _visible.Contains(function);

    private void Enqueue(IReadOnlyList<JobChange> changes)
    {
        lock (_queue)
        {
            foreach (var change in changes)
            {
                if (change.AccessOf is null && !string.Equals(change.Provider, _provider, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (_queue.Count >= MaxQueued)
                {
                    _queue.Dequeue();
                }

                _queue.Enqueue(change);
            }

            // One hand-over at a time: a slow browser gets bigger groups, not a longer line.
            if (_draining || _disposed || _queue.Count == 0)
            {
                return;
            }

            _draining = true;
        }

        _ = DispatchAsync();
    }

    private async Task DispatchAsync()
    {
        while (true)
        {
            try
            {
                await _dispatch(DrainAsync);
            }
            catch (Exception)
            {
                // The page is closing, or it couldn't show this group. Later ones must still arrive.
            }

            lock (_queue)
            {
                // More may have come in since. While the page loads, LoadAsync takes over.
                if (_queue.Count == 0 || _loading > 0 || _disposed)
                {
                    _draining = false;
                    return;
                }
            }
        }
    }

    private async Task DrainAsync()
    {
        while (_loading == 0 && !_disposed)
        {
            List<JobChange> changes;
            lock (_queue)
            {
                if (_queue.Count == 0)
                {
                    return;
                }

                changes = _queue.ToList();
                _queue.Clear();
            }

            changes.RemoveAll(c => !IsNews(c));
            if (changes.Count > 0)
            {
                await _apply(changes);
            }
        }
    }

    private bool IsNews(JobChange change)
    {
        if (change.AccessOf is not null)
        {
            return true;
        }

        if (change.At < _loadedAt || !IsVisible(change))
        {
            return false;
        }

        var key = change.Job is { } job ? "j:" + job.Id : change.Recurring is { } recurring ? "r:" + recurring.Id : change.Chain is { } chain ? "c:" + chain.Summary.Id : "h:";
        if (_newest.TryGetValue(key, out var newest) && change.At < newest)
        {
            return false;
        }

        if (_newest.Count >= MaxRemembered)
        {
            _newest.Clear();
        }

        _newest[key] = change.At;
        return true;
    }

    /// <summary>A removal without a function name says nothing the user couldn't know: it only names an id.</summary>
    private bool IsVisible(JobChange change)
    {
        bool Shown(string function) => (change.Removed && function.Length == 0) || CanSee(function);
        return (change.Job is null || Shown(change.Job.Function)) &&
               (change.Recurring is null || Shown(change.Recurring.Function)) &&
               (change.Chain is null || change.Chain.Steps.All(s => CanSee(s.Function)));
    }

    public void Dispose()
    {
        _disposed = true;
        _subscription.Dispose();
    }
}

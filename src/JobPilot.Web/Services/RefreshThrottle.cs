namespace JobPilot.Web.Services;

/// <summary>Runs a refresh soon after it is requested, but one at a time and at most every 2 seconds, however often it is requested.</summary>
internal sealed class RefreshThrottle : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly Func<Task> _refresh;
    private readonly TimeSpan _interval;
    private readonly object _lock = new();
    private bool _requested;
    private bool _running;
    private bool _disposed;

    public RefreshThrottle(Func<Task> refresh, TimeSpan? interval = null)
    {
        _refresh = refresh;
        _interval = interval ?? Interval;
    }

    public void Request()
    {
        lock (_lock)
        {
            _requested = true;
            if (_running || _disposed)
            {
                return;
            }

            _running = true;
        }

        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        while (true)
        {
            lock (_lock)
            {
                if (!_requested || _disposed)
                {
                    _running = false;
                    return;
                }

                _requested = false;
            }

            try
            {
                await _refresh();
            }
            catch (Exception)
            {
                // The page may be closing. A later change tries again.
            }

            await Task.Delay(_interval);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }
    }
}

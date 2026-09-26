using JobPilot.Jobs;
using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Live;

/// <summary>
/// Polls each provider's cheap change token and raises <see cref="Changed"/> when it moves.
/// Pages subscribe and refetch only their own data. Polling stops while nobody is subscribed.
/// </summary>
public sealed class JobChangeMonitor : BackgroundService
{
    private readonly IJobProviderRegistry _registry;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly ILogger<JobChangeMonitor> _logger;
    private readonly Dictionary<string, string> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _wake = new(0);
    private int _subscribers;

    public JobChangeMonitor(IJobProviderRegistry registry, IOptionsMonitor<JobPilotOptions> options, ILogger<JobChangeMonitor> logger)
    {
        _registry = registry;
        _options = options;
        _logger = logger;
    }

    /// <summary>Raised with the provider key when its data changed.</summary>
    public event Action<string>? Changed;

    public IDisposable Subscribe(Action<string> handler)
    {
        Changed += handler;
        if (Interlocked.Increment(ref _subscribers) == 1)
        {
            _wake.Release();
        }

        return new Subscription(this, handler);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var options = _options.CurrentValue.LiveUpdates;
            if (!options.Enabled || Volatile.Read(ref _subscribers) == 0)
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
                continue;
            }

            foreach (var provider in _registry.Providers)
            {
                var stats = provider.GetFeature<IJobStatistics>();
                if (stats is null)
                {
                    continue;
                }

                try
                {
                    var token = await stats.GetChangeTokenAsync(stoppingToken);
                    var key = provider.Descriptor.Key;
                    if (_tokens.TryGetValue(key, out var previous) && previous != token)
                    {
                        Changed?.Invoke(key);
                    }

                    _tokens[key] = token;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Checking {Provider} for changes failed.", provider.Descriptor.Key);
                }
            }

            try
            {
                await Task.Delay(options.PollInterval < TimeSpan.FromMilliseconds(500) ? TimeSpan.FromMilliseconds(500) : options.PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private JobChangeMonitor? _owner;
        private readonly Action<string> _handler;

        public Subscription(JobChangeMonitor owner, Action<string> handler)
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

using JobPilot.Options;
using JobPilot.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Hosting;

/// <summary>Removes recorded runs older than <see cref="StorageOptions.KeepRunHistoryDays"/>, every hour.</summary>
internal sealed class RunHistoryCleanup : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IRunHistoryStore? _history;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly ILogger<RunHistoryCleanup> _logger;

    public RunHistoryCleanup(IServiceProvider services, IOptionsMonitor<JobPilotOptions> options, ILogger<RunHistoryCleanup> logger)
    {
        _history = services.GetService<IRunHistoryStore>();
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_history is null)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                var days = _options.CurrentValue.Storage.KeepRunHistoryDays;
                if (days > 0)
                {
                    await _history.PruneAsync(DateTimeOffset.UtcNow.AddDays(-days), stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Removing old run history failed. JobPilot tries again in an hour.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

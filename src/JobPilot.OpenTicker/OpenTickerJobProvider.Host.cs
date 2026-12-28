using JobPilot.Jobs;
using JobPilot.Providers;
using OpenTicker.Utilities.Enums;
using OpenTicker.Utilities.Interfaces;

namespace JobPilot.OpenTicker;

public sealed partial class OpenTickerJobProvider<TTime, TCron>
{
    public async Task<HostStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var node = _scheduler.NodeIdentifier;
        var busy = await _store.TimeTickersQuery().AsNoTracking().Where(t => t.Status == TickerStatus.InProgress && t.LockHolder == node).CountAsync(cancellationToken)
                   + await _store.CronTickerOccurrencesQuery().AsNoTracking().Where(o => o.Status == TickerStatus.InProgress && o.LockHolder == node).CountAsync(cancellationToken);
        return new HostStatus(_host.IsRunning ? HostState.Running : HostState.Stopped, node, _scheduler.MaxConcurrency, busy, null);
    }

    public async Task ControlAsync(HostAction action, CancellationToken cancellationToken = default)
    {
        switch (action)
        {
            case HostAction.Start:
                if (!_host.IsRunning) await _host.StartAsync(cancellationToken);
                break;
            case HostAction.Stop:
                if (_host.IsRunning) await _host.StopAsync(cancellationToken);
                break;
            case HostAction.Restart:
                if (_host.IsRunning) await _host.StopAsync(cancellationToken);
                await _host.StartAsync(cancellationToken);
                break;
        }
    }
}

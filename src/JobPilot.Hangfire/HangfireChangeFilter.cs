using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.Extensions.Hosting;

namespace JobPilot.Hangfire;

/// <summary>
/// Reports every job state change in this process: jobs it enqueues and jobs its Hangfire server runs. Hangfire calls it just
/// before saving the change; JobPilot waits a moment before it reads.
/// </summary>
internal sealed class HangfireChangeFilter : IApplyStateFilter, IHostedService
{
    private readonly HangfireJobProvider _provider;

    public HangfireChangeFilter(HangfireJobProvider provider)
    {
        _provider = provider;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        GlobalJobFilters.Filters.Add(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        GlobalJobFilters.Filters.Remove(this);
        return Task.CompletedTask;
    }

    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction) => _provider.ReportChange(context.Storage);

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
    }
}

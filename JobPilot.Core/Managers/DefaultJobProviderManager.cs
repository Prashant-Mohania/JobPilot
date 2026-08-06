using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;
using JobPilot.Abstractions.Providers;

namespace JobPilot.Core.Managers;

public class DefaultJobProviderManager : IJobProviderManager
{
    private readonly IEnumerable<IJobProvider> _providers;

    public DefaultJobProviderManager(IEnumerable<IJobProvider> providers)
    {
        _providers = providers;
    }

    public IEnumerable<IJobProvider> GetProviders() => _providers;

    public IJobProvider? GetProvider(string name) => _providers.FirstOrDefault(p => p.DisplayName == name);

    public async Task<PaginatedList<JobInfo>> GetJobsAsync(string? providerName = null, JobStatus? status = null, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(providerName))
        {
            var provider = GetProvider(providerName);
            return provider != null ? await provider.GetJobsAsync(status, page, pageSize, ct) : new PaginatedList<JobInfo>();
        }

        // For multiple providers, we'd need a multi-provider pagination strategy.
        // For now, if no provider is specified, we fetch from the first configured provider.
        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetJobsAsync(status, page, pageSize, ct) : new PaginatedList<JobInfo>();
    }
    
    public async Task<PaginatedList<JobInfo>> GetRecentGlobalHistoryAsync(int pageSize = 10, CancellationToken ct = default)
    {
        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetRecentGlobalHistoryAsync(pageSize, ct) : new PaginatedList<JobInfo>();
    }

    public async Task<PaginatedList<RecurringJobInfo>> GetRecurringJobsAsync(string? providerName = null, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(providerName))
        {
            var provider = GetProvider(providerName);
            return provider != null ? await provider.GetRecurringJobsAsync(page, pageSize, ct) : new PaginatedList<RecurringJobInfo>();
        }

        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetRecurringJobsAsync(page, pageSize, ct) : new PaginatedList<RecurringJobInfo>();
    }

    public async Task DeleteJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.DeleteJobAsync(jobId, ct);
    }

    public async Task<string> CreateJobAsync(string providerName, JobRequest request, CancellationToken ct = default)
    {
        var provider = string.IsNullOrEmpty(providerName) ? _providers.FirstOrDefault(p => p.IsConfigured) : GetProvider(providerName);
        if (provider != null) return await provider.CreateJobAsync(request, ct);
        return string.Empty;
    }

    public async Task UpdateJobAsync(string providerName, string jobId, JobRequest request, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.UpdateJobAsync(jobId, request, ct);
    }

    public async Task TriggerRecurringJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.TriggerRecurringJobAsync(jobId, ct);
    }

    public async Task DeleteRecurringJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.DeleteRecurringJobAsync(jobId, ct);
    }

    public async Task<string> CreateRecurringJobAsync(string providerName, RecurringJobRequest request, CancellationToken ct = default)
    {
        var provider = string.IsNullOrEmpty(providerName) ? _providers.FirstOrDefault(p => p.IsConfigured) : GetProvider(providerName);
        if (provider != null) return await provider.CreateRecurringJobAsync(request, ct);
        return string.Empty;
    }

    public async Task UpdateRecurringJobAsync(string providerName, string jobId, RecurringJobRequest request, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.UpdateRecurringJobAsync(jobId, request, ct);
    }

    public async Task<PaginatedList<JobInfo>> GetRecurringJobHistoryAsync(string providerName, string jobId, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        return provider != null ? await provider.GetRecurringJobHistoryAsync(jobId, page, pageSize, ct) : new PaginatedList<JobInfo>();
    }

    public async Task<PaginatedList<ChainJobInfo>> GetChainJobsAsync(string? providerName = null, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(providerName))
        {
            var provider = GetProvider(providerName);
            return provider != null ? await provider.GetChainJobsAsync(page, pageSize, ct) : new PaginatedList<ChainJobInfo>();
        }
        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetChainJobsAsync(page, pageSize, ct) : new PaginatedList<ChainJobInfo>();
    }

    public async Task<string> CreateChainJobAsync(string providerName, ChainJobRequest request, CancellationToken ct = default)
    {
        var provider = string.IsNullOrEmpty(providerName) ? _providers.FirstOrDefault(p => p.IsConfigured) : GetProvider(providerName);
        if (provider != null) return await provider.CreateChainJobAsync(request, ct);
        return string.Empty;
    }

    public async Task UpdateChainJobAsync(string providerName, string jobId, ChainJobRequest request, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.UpdateChainJobAsync(jobId, request, ct);
    }

    public async Task TriggerChainJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.TriggerChainJobAsync(jobId, ct);
    }

    public async Task DeleteChainJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.DeleteChainJobAsync(jobId, ct);
    }

    public async Task<IEnumerable<string>> GetAvailableFunctionsAsync(string? providerName = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(providerName))
        {
            var provider = GetProvider(providerName);
            return provider != null ? await provider.GetAvailableFunctionsAsync(ct) : Enumerable.Empty<string>();
        }

        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetAvailableFunctionsAsync(ct) : Enumerable.Empty<string>();
    }

    public async Task CancelJobAsync(string providerName, string jobId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.CancelJobAsync(jobId, ct);
    }

    public async Task DeleteJobsBatchAsync(string providerName, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.DeleteJobsBatchAsync(ids, ct);
    }

    public async Task ToggleRecurringJobAsync(string providerName, string jobId, bool enabled, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.ToggleRecurringJobAsync(jobId, enabled, ct);
    }

    public async Task<PaginatedList<RecurringJobOccurrenceInfo>> GetRecurringJobOccurrencesAsync(string providerName, string jobId, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        return provider != null ? await provider.GetRecurringJobOccurrencesAsync(jobId, page, pageSize, ct) : new PaginatedList<RecurringJobOccurrenceInfo>();
    }

    public async Task DeleteRecurringJobOccurrenceAsync(string providerName, string occurrenceId, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.DeleteRecurringJobOccurrenceAsync(occurrenceId, ct);
    }

    public async Task<HostStatusInfo> GetHostStatusAsync(string? providerName = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(providerName))
        {
            var provider = GetProvider(providerName);
            return provider != null ? await provider.GetHostStatusAsync(ct) : new HostStatusInfo { State = HostState.Unknown, Message = "Provider not found" };
        }
        var first = _providers.FirstOrDefault(p => p.IsConfigured);
        return first != null ? await first.GetHostStatusAsync(ct) : new HostStatusInfo { State = HostState.Unknown, Message = "No active provider" };
    }

    public async Task ControlHostAsync(string providerName, string action, CancellationToken ct = default)
    {
        var provider = GetProvider(providerName);
        if (provider != null) await provider.ControlHostAsync(action, ct);
    }
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;
using JobPilot.Abstractions.Providers;

namespace JobPilot.Core.Managers;

public interface IJobProviderManager
{
    IEnumerable<IJobProvider> GetProviders();
    IJobProvider? GetProvider(string name);

    Task<PaginatedList<JobInfo>> GetJobsAsync(string? providerName = null, JobStatus? status = null, int page = 1, int pageSize = 10, CancellationToken ct = default);
    Task<PaginatedList<JobInfo>> GetRecentGlobalHistoryAsync(int pageSize = 10, CancellationToken ct = default);
    Task<PaginatedList<RecurringJobInfo>> GetRecurringJobsAsync(string? providerName = null, int page = 1, int pageSize = 10, CancellationToken ct = default);

    Task DeleteJobAsync(string providerName, string jobId, CancellationToken ct = default);
    Task<string> CreateJobAsync(string providerName, JobRequest request, CancellationToken ct = default);
    Task UpdateJobAsync(string providerName, string jobId, JobRequest request, CancellationToken ct = default);

    Task TriggerRecurringJobAsync(string providerName, string jobId, CancellationToken ct = default);
    Task DeleteRecurringJobAsync(string providerName, string jobId, CancellationToken ct = default);
    Task<string> CreateRecurringJobAsync(string providerName, RecurringJobRequest request, CancellationToken ct = default);
    Task UpdateRecurringJobAsync(string providerName, string jobId, RecurringJobRequest request, CancellationToken ct = default);
    Task<PaginatedList<JobInfo>> GetRecurringJobHistoryAsync(string providerName, string jobId, int page = 1, int pageSize = 10, CancellationToken ct = default);

    Task<PaginatedList<ChainJobInfo>> GetChainJobsAsync(string? providerName = null, int page = 1, int pageSize = 10, CancellationToken ct = default);
    Task<string> CreateChainJobAsync(string providerName, ChainJobRequest request, CancellationToken ct = default);
    Task UpdateChainJobAsync(string providerName, string jobId, ChainJobRequest request, CancellationToken ct = default);
    Task TriggerChainJobAsync(string providerName, string jobId, CancellationToken ct = default);
    Task DeleteChainJobAsync(string providerName, string jobId, CancellationToken ct = default);

    Task<IEnumerable<string>> GetAvailableFunctionsAsync(string? providerName = null, CancellationToken ct = default);

    Task CancelJobAsync(string providerName, string jobId, CancellationToken ct = default);
    Task DeleteJobsBatchAsync(string providerName, IEnumerable<string> ids, CancellationToken ct = default);

    Task ToggleRecurringJobAsync(string providerName, string jobId, bool enabled, CancellationToken ct = default);
    Task<PaginatedList<RecurringJobOccurrenceInfo>> GetRecurringJobOccurrencesAsync(string providerName, string jobId, int page = 1, int pageSize = 10, CancellationToken ct = default);
    Task DeleteRecurringJobOccurrenceAsync(string providerName, string occurrenceId, CancellationToken ct = default);

    Task<HostStatusInfo> GetHostStatusAsync(string? providerName = null, CancellationToken ct = default);
    Task ControlHostAsync(string providerName, string action, CancellationToken ct = default);
}

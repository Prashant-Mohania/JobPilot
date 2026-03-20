using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Abstractions.Providers;

/// <summary>
/// The core contract any background job scheduler (TickerQ, Hangfire, Quartz) must implement.
/// JobPilot UI calls these methods to render the dashboard.
/// </summary>
public interface IJobProvider
{
    string DisplayName { get; }
    bool IsConfigured { get; }

    // Metrics & Charts
    Task<IDictionary<JobStatus, int>> GetJobStatusCountsAsync(CancellationToken cancellationToken = default);
    Task<IEnumerable<TimeChartPoint>> GetTimelineChartDataAsync(int days, CancellationToken cancellationToken = default);
    Task<DateTime?> GetNextOccurrenceAsync(CancellationToken cancellationToken = default);

    // Servers
    Task<IEnumerable<ServerInfo>> GetActiveServersAsync(CancellationToken cancellationToken = default);

    // Jobs
    Task<PaginatedList<JobInfo>> GetJobsAsync(JobStatus? status, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<PaginatedList<JobInfo>> GetRecentGlobalHistoryAsync(int pageSize = 10, CancellationToken cancellationToken = default);
    Task<JobInfo?> GetJobByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<string> CreateJobAsync(JobRequest request, CancellationToken cancellationToken = default);
    Task UpdateJobAsync(string id, JobRequest request, CancellationToken cancellationToken = default);
    Task DeleteJobAsync(string id, CancellationToken cancellationToken = default);

    // Recurring Jobs
    Task<PaginatedList<RecurringJobInfo>> GetRecurringJobsAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<string> CreateRecurringJobAsync(RecurringJobRequest request, CancellationToken cancellationToken = default);
    Task UpdateRecurringJobAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken = default);
    Task TriggerRecurringJobAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteRecurringJobAsync(string id, CancellationToken cancellationToken = default);
    Task<PaginatedList<JobInfo>> GetRecurringJobHistoryAsync(string id, int page, int pageSize, CancellationToken cancellationToken = default);

    // Chain Jobs
    Task<PaginatedList<ChainJobInfo>> GetChainJobsAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<string> CreateChainJobAsync(ChainJobRequest request, CancellationToken cancellationToken = default);
    Task UpdateChainJobAsync(string id, ChainJobRequest request, CancellationToken cancellationToken = default);
    Task TriggerChainJobAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteChainJobAsync(string id, CancellationToken cancellationToken = default);

    // Metadata
    Task<IEnumerable<string>> GetAvailableFunctionsAsync(CancellationToken cancellationToken = default);
}

public class ChainJobInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ParentService { get; set; } = string.Empty;
    public int Depth { get; set; }
    public int TotalServices { get; set; }
    public DateTime? LastExecution { get; set; }
    public JobStatus LastJobStatus { get; set; }
    public IDictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();
}

public class ChainJobRequest
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BaseFunctionName { get; set; } = string.Empty;
    public string BaseArgumentsJson { get; set; } = string.Empty;
    // For saving/updating children sequences
    public List<ChainJobStep> Steps { get; set; } = new();
}

public class ChainJobStep
{
    public string FunctionName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = string.Empty;
    public int Order { get; set; }
}

public class JobRequest
{
    public string FunctionName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime? ExecutionTime { get; set; }
    public int Retries { get; set; }
    public string? ArgumentsJson { get; set; }
    public string? TimeZoneId { get; set; }
}

public class RecurringJobRequest
{
    public string FunctionName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CronExpression { get; set; } = string.Empty;
    public int Retries { get; set; }
    public string? ArgumentsJson { get; set; }
    public string? TimeZoneId { get; set; }
}

public class ServerInfo
{
    public string Name { get; set; } = string.Empty;
    public int ActiveWorkers { get; set; }
    public DateTime Heartbeat { get; set; }
}

public class TimeChartPoint
{
    public DateTime Date { get; set; }
    public IDictionary<JobStatus, int> Counts { get; set; } = new Dictionary<JobStatus, int>();
}

public class PaginatedList<T>
{
    public IEnumerable<T> Items { get; set; } = Array.Empty<T>();
    public int TotalCount { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

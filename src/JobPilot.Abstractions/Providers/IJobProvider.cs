using JobPilot.Jobs;

namespace JobPilot.Providers;

[Flags]
public enum ProviderCapabilities
{
    None = 0,
    OneTimeJobs = 1,
    RecurringJobs = 2,
    PauseRecurring = 4,
    Chains = 8,
    CancelRunning = 16,
    HostControl = 32,
    /// <summary>Retries and the waits between them can be set per job.</summary>
    RetryIntervals = 64,
    Statistics = 128
}

/// <param name="Key">Stable lowercase key, for example <c>openticker</c>.</param>
/// <param name="ScheduleTimeZone">Time zone cron expressions are evaluated in.</param>
public sealed record ProviderDescriptor(
    string Key,
    string DisplayName,
    string Version,
    ProviderCapabilities Capabilities,
    TimeZoneInfo ScheduleTimeZone);

public sealed record ProviderHealth(bool IsHealthy, string? Message);

/// <summary>
/// A scheduler adapter. Implement the root, then expose whichever feature interfaces the scheduler supports
/// through <see cref="GetFeature{TFeature}"/>. JobPilot hides anything a provider doesn't support.
/// </summary>
public interface IJobProvider
{
    ProviderDescriptor Descriptor { get; }

    Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default);

    TFeature? GetFeature<TFeature>() where TFeature : class;
}

public interface IFunctionCatalog
{
    Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(CancellationToken cancellationToken = default);
}

public interface IOneTimeJobs
{
    Task<PagedResult<JobSummary>> QueryAsync(JobQuery query, CancellationToken cancellationToken = default);
    Task<JobDetail?> GetAsync(string id, CancellationToken cancellationToken = default);
    Task<string> CreateAsync(OneTimeJobRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(string id, OneTimeJobRequest request, CancellationToken cancellationToken = default);
    Task<int> DeleteAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Requests cancellation of a running job. Returns false if it isn't running on this node.</summary>
    Task<bool> CancelAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Schedules a new job with the same function, arguments and retry policy, to run now.</summary>
    Task<string> RetryAsync(string id, CancellationToken cancellationToken = default);
}

public interface IRecurringJobs
{
    Task<PagedResult<RecurringJobSummary>> QueryAsync(RecurringJobQuery query, CancellationToken cancellationToken = default);
    Task<RecurringJobDetail?> GetAsync(string id, CancellationToken cancellationToken = default);
    Task<string> CreateAsync(RecurringJobRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken = default);
    Task SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default);
    Task TriggerAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
    Task<PagedResult<RecurringRun>> QueryRunsAsync(string id, RunQuery query, CancellationToken cancellationToken = default);
    Task<string?> GetRunFunctionAsync(string runId, CancellationToken cancellationToken = default);
    Task DeleteRunAsync(string runId, CancellationToken cancellationToken = default);
}

public interface IChainJobs
{
    Task<PagedResult<ChainSummary>> QueryAsync(ChainQuery query, CancellationToken cancellationToken = default);
    Task<ChainDetail?> GetAsync(string id, CancellationToken cancellationToken = default);
    Task<string> CreateAsync(ChainRequest request, CancellationToken cancellationToken = default);

    /// <summary>Replaces a chain that hasn't started yet. Throws if it already started.</summary>
    Task UpdateAsync(string id, ChainRequest request, CancellationToken cancellationToken = default);

    /// <summary>Starts a new copy of the chain now. Returns the new chain id.</summary>
    Task<string> TriggerAsync(string id, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IJobStatistics
{
    Task<StatsSummary> GetSummaryAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<JobSummary>> GetRunningAsync(IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many jobs and runs failed in the range. Every page shows it, so override it when the scheduler can count
    /// failures without building the whole summary.
    /// </summary>
    async Task<int> CountFailedAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default) =>
        (await GetSummaryAsync(range, allowedFunctions, cancellationToken)).Counts.Failed;

    /// <summary>
    /// A cheap token that changes whenever anything visible in the dashboard changes (a job added, updated or run).
    /// While a dashboard is open, JobPilot compares it every few seconds, or every 30 seconds if the provider also
    /// implements <see cref="IJobChangeFeed"/>.
    /// </summary>
    Task<string> GetChangeTokenAsync(CancellationToken cancellationToken = default);
}

public interface IHostController
{
    Task<HostStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    Task ControlAsync(HostAction action, CancellationToken cancellationToken = default);
}

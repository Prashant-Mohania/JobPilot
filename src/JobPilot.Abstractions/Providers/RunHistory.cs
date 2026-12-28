using JobPilot.Jobs;

namespace JobPilot.Providers;

/// <summary>One run of a job, kept by JobPilot for schedulers that don't keep a history themselves (Quartz.NET).</summary>
public sealed class RunRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary><see cref="ProviderDescriptor.Key"/> of the provider that wrote it.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>The recurring job this run belongs to, or null for a one-time job.</summary>
    public string? RecurringJobId { get; set; }

    public string Function { get; set; } = string.Empty;
    public string? Description { get; set; }
    public JobStatus Status { get; set; }
    public DateTimeOffset ScheduledFor { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public long? DurationMs { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public string? ErrorStackTrace { get; set; }
    public string? ArgumentsJson { get; set; }

    /// <summary>The machine or scheduler instance that ran it.</summary>
    public string? Worker { get; set; }

    /// <summary>The scheduler's own id for the execution, used to stop it.</summary>
    public string? ExecutionId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum RunKind
{
    All,
    OneTime,
    Recurring
}

public sealed record RunHistoryQuery
{
    public RunKind Kind { get; init; } = RunKind.All;
    public string? RecurringJobId { get; init; }
    public JobStatus? Status { get; init; }
    public string? Search { get; init; }
    public IReadOnlyCollection<string>? Functions { get; init; }

    /// <summary>When not null, only runs of these functions are returned.</summary>
    public IReadOnlyCollection<string>? AllowedFunctions { get; init; }

    public DateTimeOffset? ScheduledFrom { get; init; }
    public DateTimeOffset? ScheduledTo { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 25;
}

/// <summary>
/// Run history in JobPilot's own storage. Every call is scoped to one provider key.
/// Safe to use from singletons and from several threads.
/// </summary>
public interface IRunHistoryStore
{
    /// <summary>Adds the run, or replaces the stored one with the same id.</summary>
    Task SaveAsync(RunRecord run, CancellationToken cancellationToken = default);

    Task<RunRecord?> FindAsync(string provider, string id, CancellationToken cancellationToken = default);

    /// <summary>Newest first, with the total number of matches.</summary>
    Task<(IReadOnlyList<RunRecord> Items, int TotalCount)> QueryAsync(string provider, RunHistoryQuery query, CancellationToken cancellationToken = default);

    /// <summary>The last finished runs of each recurring job, newest first.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<RunRecord>>> GetRecentAsync(string provider, IReadOnlyCollection<string> recurringJobIds, int count,
        CancellationToken cancellationToken = default);

    /// <summary>Runs per status. With a range, only runs that finished inside it are counted.</summary>
    Task<IReadOnlyDictionary<JobStatus, int>> CountByStatusAsync(string provider, TimeRange? finishedIn, IReadOnlyCollection<string>? allowedFunctions,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAsync(string provider, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Changes whenever a run is added, updated or removed.</summary>
    Task<string> GetChangeTokenAsync(string provider, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks runs left as running by <paramref name="worker"/> as failed. Called when that worker starts again,
    /// because whatever it was running died with the old process.
    /// </summary>
    Task<int> FailInterruptedAsync(string provider, string worker, string error, CancellationToken cancellationToken = default);

    /// <summary>Removes runs of every provider that were created before <paramref name="before"/>.</summary>
    Task<int> PruneAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
}

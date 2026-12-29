using System.Text.Json.Serialization;

namespace JobPilot.Jobs;

/// <summary>Normalised run status shared by every provider.</summary>
public enum JobStatus
{
    Scheduled,
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Skipped
}

/// <summary>When a chain step runs, relative to how the previous step ended.</summary>
public enum StepCondition
{
    OnSuccess,
    OnFailure,
    OnCancelled,
    OnFailureOrCancelled,
    Always
}

public enum JobPriority
{
    Low,
    Normal,
    High,
    LongRunning
}

/// <summary>A job function the scheduler knows how to run.</summary>
public sealed record FunctionInfo(
    string Name,
    JobPriority Priority,
    int MaxConcurrency,
    string? DefaultCron,
    string? RequestType,
    string? RequestExampleJson);

/// <summary>A one-time job as shown in lists.</summary>
public sealed record JobSummary(
    string Id,
    string Function,
    string? Description,
    JobStatus Status,
    DateTimeOffset? ScheduledFor,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    TimeSpan? Duration,
    int Attempts,
    int MaxAttempts,
    string? Error,
    string? Worker,
    bool IsChainRoot,
    string? ParentId)
{
    private const string RecurringPrefix = "recurring:";

    /// <summary>The recurring job this is a run of, or null.</summary>
    [JsonIgnore]
    public string? RecurringId => ParentId is { } parent && parent.StartsWith(RecurringPrefix, StringComparison.Ordinal) ? parent[RecurringPrefix.Length..] : null;
}

/// <summary>A one-time job with everything the detail panel needs.</summary>
public sealed record JobDetail(
    JobSummary Summary,
    string? ArgumentsJson,
    IReadOnlyList<int> RetryIntervalsSeconds,
    string? SkippedReason,
    string? ErrorStackTrace,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <param name="Cron">
/// 6-field cron with seconds first. When the scheduler's own schedule can't be written that way, its raw text (or an empty
/// string for schedules that aren't cron), with <paramref name="ScheduleDescription"/> set.
/// </param>
/// <param name="ScheduleDescription">Plain-English schedule from the provider. Null means describe <paramref name="Cron"/>.</param>
/// <param name="TimeZoneId">Set when this schedule runs in another time zone than the provider's default.</param>
public sealed record RecurringJobSummary(
    string Id,
    string Function,
    string? Description,
    string Cron,
    bool IsEnabled,
    DateTimeOffset? NextRunAt,
    DateTimeOffset? LastRunAt,
    JobStatus? LastStatus,
    IReadOnlyList<JobStatus> RecentStatuses,
    int Retries,
    bool IsSystemPaused = false,
    string? ScheduleDescription = null,
    string? TimeZoneId = null);

public sealed record RecurringJobDetail(
    RecurringJobSummary Summary,
    string? ArgumentsJson,
    IReadOnlyList<int> RetryIntervalsSeconds,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>One run (occurrence) of a recurring job.</summary>
public sealed record RecurringRun(
    string Id,
    string RecurringJobId,
    JobStatus Status,
    DateTimeOffset ScheduledFor,
    DateTimeOffset? StartedAt,
    TimeSpan? Duration,
    int Attempts,
    string? Error,
    string? SkippedReason,
    string? Worker);

public sealed record ChainSummary(
    string Id,
    string Name,
    string? Description,
    int StepCount,
    JobStatus Status,
    DateTimeOffset? ScheduledFor,
    DateTimeOffset? LastRunAt)
{
    /// <summary>Set by providers that can, so a list can follow the steps of its chains. Not part of the REST API.</summary>
    [JsonIgnore]
    public IReadOnlyList<ChainStepInfo> Steps { get; init; } = Array.Empty<ChainStepInfo>();

    /// <summary>The status of a chain as a whole. <paramref name="steps"/> are in order.</summary>
    public static JobStatus StatusOf(IReadOnlyList<ChainStepInfo> steps)
    {
        var statuses = steps.Select(s => s.Status ?? JobStatus.Scheduled).ToList();
        if (statuses.Contains(JobStatus.Running) || statuses.Contains(JobStatus.Queued)) return JobStatus.Running;
        if (statuses.Count == 0 || statuses[0] == JobStatus.Scheduled) return JobStatus.Scheduled;
        if (statuses.Contains(JobStatus.Failed)) return JobStatus.Failed;
        if (statuses.Contains(JobStatus.Cancelled)) return JobStatus.Cancelled;
        if (statuses.All(s => s is JobStatus.Succeeded or JobStatus.Skipped)) return JobStatus.Succeeded;
        return statuses.Contains(JobStatus.Scheduled) ? JobStatus.Running : JobStatus.Succeeded;
    }
}

public sealed record ChainStepInfo(
    string Id,
    int Order,
    string Function,
    StepCondition Condition,
    JobStatus? Status,
    TimeSpan? Duration,
    string? Error,
    string? ArgumentsJson);

public sealed record ChainDetail(ChainSummary Summary, IReadOnlyList<ChainStepInfo> Steps);

public sealed record UpcomingRun(string JobId, string Function, bool IsRecurring, DateTimeOffset At);

public sealed record StatusCounts(int Scheduled, int Queued, int Running, int Succeeded, int Failed, int Cancelled, int Skipped)
{
    public static StatusCounts Empty { get; } = new(0, 0, 0, 0, 0, 0, 0);

    public int Finished => Succeeded + Failed;

    public double? SuccessRate => Finished == 0 ? null : (double)Succeeded / Finished;
}

public sealed record TimelineBucket(DateTimeOffset Start, int Succeeded, int Failed, int Cancelled);

public sealed record StatsSummary(StatusCounts Counts, TimeSpan? LongestRunning, int RecurringDueNextHour, int OneTimeDueNextHour);

public enum HostState
{
    Running,
    Stopped,
    Unknown
}

public sealed record HostStatus(HostState State, string NodeName, int MaxConcurrency, int Busy, string? LastError);

public enum HostAction
{
    Start,
    Stop,
    Restart
}

using System.Text.Json.Serialization;
using JobPilot.Jobs;

namespace JobPilot.Providers;

/// <summary>
/// Something changed in a scheduler, with enough detail for open pages to show it without reading the database.
/// It never carries a job's arguments. Pages only show it to users who may see the function.
/// </summary>
public sealed record JobChange
{
    /// <summary>The provider's key, for example <c>quartz</c>. JobPilot fills it in for changes from an <see cref="IJobChangeFeed"/>.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>A one-time job, or a run of a recurring job (with <c>recurring:{id}</c> as its parent), as it is now.</summary>
    public JobSummary? Job { get; init; }

    /// <summary>Whether <see cref="IOneTimeJobs.QueryAsync"/> lists <see cref="Job"/>.</summary>
    public bool InJobList { get; init; }

    /// <summary><see cref="Job"/> didn't exist before this change.</summary>
    public bool IsNew { get; init; }

    /// <summary>The status <see cref="Job"/> had before, if the scheduler knows it. It keeps the counts on open pages right.</summary>
    public JobStatus? PreviousStatus { get; init; }

    /// <summary>When the recurring job behind <see cref="Job"/> runs next, if the scheduler says so.</summary>
    public DateTimeOffset? NextRunAt { get; init; }

    /// <summary>A recurring job as it is now. Without any recent runs, pages keep the ones they already show.</summary>
    public RecurringJobSummary? Recurring { get; init; }

    /// <summary>A chain as it is now, without the arguments of its steps.</summary>
    public ChainDetail? Chain { get; init; }

    /// <summary><see cref="Job"/>, <see cref="Recurring"/> or <see cref="Chain"/> no longer exists. Only their ids are needed then.</summary>
    public bool Removed { get; init; }

    /// <summary>The scheduler started or stopped.</summary>
    public HostStatus? Host { get; init; }

    /// <summary>Set by JobPilot when an admin changes what a user may do: the user's id, or <c>*</c> for everybody.</summary>
    public string? AccessOf { get; init; }

    /// <summary>
    /// When this was true, by this server's clock. JobPilot fills it in on arrival. Pages use it to skip what they had already
    /// loaded, so set it only for details that were read earlier than they are reported.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset At { get; init; }

    public static JobSummary RemovedJob(string id) =>
        new(id, string.Empty, null, JobStatus.Scheduled, null, null, null, null, 0, 0, null, null, false, null);

    public static RecurringJobSummary RemovedRecurring(string id) =>
        new(id, string.Empty, null, string.Empty, false, null, null, null, Array.Empty<JobStatus>(), 0);
}

/// <summary>
/// Implemented by providers whose scheduler reports changes as they happen. Open pages stay current only through these reports:
/// JobPilot never checks the database for changes.
/// </summary>
public interface IJobChangeFeed
{
    /// <summary>Raised on the scheduler's own threads, once the change is stored. Handlers return at once and never throw.</summary>
    event Action<JobChange>? Changed;
}

/// <summary>Carries changes between servers, so a dashboard sees jobs that run elsewhere. JobPilot.Redis has one.</summary>
public interface IJobChangeChannel
{
    /// <summary>Tells the other servers, in order. JobPilot logs a failure and carries on.</summary>
    Task SendAsync(IReadOnlyList<JobChange> changes, CancellationToken cancellationToken);

    /// <summary>Calls <paramref name="received"/> for changes sent by other servers until cancelled. If it throws, JobPilot calls it again later.</summary>
    Task ListenAsync(Action<IReadOnlyList<JobChange>> received, CancellationToken cancellationToken);
}

namespace JobPilot.Providers;

/// <summary>What changed, so that pages showing something else don't have to refresh.</summary>
[Flags]
public enum JobChangeKinds
{
    None = 0,
    /// <summary>One-time jobs and chains.</summary>
    Jobs = 1,
    /// <summary>Recurring jobs and their runs.</summary>
    Recurring = 2,
    /// <summary>The scheduler started or stopped.</summary>
    Host = 4,
    All = Jobs | Recurring | Host
}

/// <summary>Something changed in a scheduler. It carries no job data: pages load that themselves, with the user's permissions.</summary>
/// <param name="Provider">The provider's key, for example <c>quartz</c>.</param>
public sealed record JobChange(string Provider, JobChangeKinds Kinds);

/// <summary>
/// Implemented by providers whose scheduler reports changes as they happen. JobPilot then checks
/// <see cref="IJobStatistics.GetChangeTokenAsync"/> only now and then, to catch what the scheduler didn't report.
/// </summary>
public interface IJobChangeFeed
{
    /// <summary>Raised on the scheduler's own threads. Handlers must return at once and never throw.</summary>
    event Action<JobChangeKinds>? Changed;
}

/// <summary>Carries changes between servers, so a dashboard sees jobs that run elsewhere. JobPilot.Redis has one.</summary>
public interface IJobChangeChannel
{
    /// <summary>Tells the other servers. JobPilot logs a failure and carries on.</summary>
    Task SendAsync(JobChange change, CancellationToken cancellationToken);

    /// <summary>Calls <paramref name="received"/> for changes sent by other servers until cancelled. If it throws, JobPilot calls it again later.</summary>
    Task ListenAsync(Action<JobChange> received, CancellationToken cancellationToken);
}

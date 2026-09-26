namespace JobPilot.Jobs;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public static PagedResult<T> Empty(int page, int pageSize) => new(Array.Empty<T>(), 0, page, pageSize);

    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>A half-open time window [From, To).</summary>
public sealed record TimeRange(DateTimeOffset From, DateTimeOffset To)
{
    public static TimeRange LastHours(int hours, DateTimeOffset? now = null)
    {
        var end = now ?? DateTimeOffset.UtcNow;
        return new TimeRange(end.AddHours(-hours), end);
    }
}

/// <summary>
/// Base query. <see cref="AllowedFunctions"/> is set by JobPilot, not by callers: when it is not null,
/// providers must only return jobs whose function is in the set.
/// </summary>
public abstract record QueryBase
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public string? Search { get; init; }
    public IReadOnlyCollection<string>? Functions { get; init; }
    public IReadOnlyCollection<string>? AllowedFunctions { get; init; }

    public int SafePage => Math.Max(1, Page);
    public int SafePageSize => Math.Clamp(PageSize, 1, 200);
}

public sealed record JobQuery : QueryBase
{
    public JobStatus? Status { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }

    /// <summary>When true, chain children are excluded and only top-level jobs are listed.</summary>
    public bool TopLevelOnly { get; init; } = true;
}

public sealed record RecurringJobQuery : QueryBase
{
    public bool? IsEnabled { get; init; }
}

public sealed record RunQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public JobStatus? Status { get; init; }

    public int SafePage => Math.Max(1, Page);
    public int SafePageSize => Math.Clamp(PageSize, 1, 200);
}

public sealed record ChainQuery : QueryBase;

public sealed record OneTimeJobRequest
{
    public required string Function { get; init; }
    public string? Description { get; init; }

    /// <summary>When to run. Null means now.</summary>
    public DateTimeOffset? RunAt { get; init; }

    public string? ArgumentsJson { get; init; }
    public int Retries { get; init; }
    public IReadOnlyList<int>? RetryIntervalsSeconds { get; init; }
}

public sealed record RecurringJobRequest
{
    public required string Function { get; init; }
    public string? Description { get; init; }
    public required string Cron { get; init; }
    public string? ArgumentsJson { get; init; }
    public int Retries { get; init; }
    public IReadOnlyList<int>? RetryIntervalsSeconds { get; init; }
    public bool IsEnabled { get; init; } = true;
}

public sealed record ChainStepRequest
{
    public required string Function { get; init; }
    public StepCondition Condition { get; init; } = StepCondition.OnSuccess;
    public string? ArgumentsJson { get; init; }
}

public sealed record ChainRequest
{
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>When to start the chain. Null means now.</summary>
    public DateTimeOffset? RunAt { get; init; }

    public required string RootFunction { get; init; }
    public string? RootArgumentsJson { get; init; }
    public IReadOnlyList<ChainStepRequest> Steps { get; init; } = Array.Empty<ChainStepRequest>();
}

using JobPilot.Jobs;
using JobPilot.Providers;
using OpenTicker.Utilities;
using OpenTicker.Utilities.Enums;
using OpenTicker.Utilities.Interfaces;
using static JobPilot.OpenTicker.OpenTickerMapping;

namespace JobPilot.OpenTicker;

public sealed partial class OpenTickerJobProvider<TTime, TCron>
{
    async Task<PagedResult<JobSummary>> IOneTimeJobs.QueryAsync(JobQuery query, CancellationToken cancellationToken)
    {
        var q = FilterTime(_store.TimeTickersQuery().AsNoTracking(), query);
        if (query.TopLevelOnly)
        {
            q = q.Where(t => t.ParentId == null);
        }

        if (query.Status is { } status)
        {
            var statuses = ToTickerStatuses(status);
            q = q.Where(t => statuses.Contains(t.Status));
        }

        if (query.From is { } from)
        {
            var f = from.UtcDateTime;
            q = q.Where(t => t.ExecutionTime >= f);
        }

        if (query.To is { } to)
        {
            var tt = to.UtcDateTime;
            q = q.Where(t => t.ExecutionTime < tt);
        }

        var page = await q.OrderByDescending(t => t.ExecutionTime).ToPaginatedAsync(query.SafePage, query.SafePageSize, cancellationToken);
        var ids = page.Items.Select(t => (Guid?)t.Id).ToList();
        var parents = ids.Count == 0
            ? new HashSet<Guid>()
            : (await _store.TimeTickersQuery().AsNoTracking().Where(t => ids.Contains(t.ParentId)).ToArrayAsync(cancellationToken))
                .Select(t => t.ParentId!.Value).ToHashSet();
        return Page(page, t => ToSummary(t, parents.Contains(t.Id)));
    }

    async Task<JobDetail?> IOneTimeJobs.GetAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var guid))
        {
            return null;
        }

        var ticker = await _store.TimeTickersQuery().AsNoTracking().Where(t => t.Id == guid).FirstOrDefaultAsync(cancellationToken);
        if (ticker is null)
        {
            return null;
        }

        var hasChildren = await _store.TimeTickersQuery().AsNoTracking().Where(t => t.ParentId == guid).CountAsync(cancellationToken) > 0;
        return ToDetail(ticker, hasChildren);
    }

    async Task<string> IOneTimeJobs.CreateAsync(OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        EnsureFunctionExists(request.Function);
        var ticker = new TTime
        {
            Function = request.Function,
            Description = request.Description ?? string.Empty,
            ExecutionTime = request.RunAt?.UtcDateTime,
            Request = EncodeArguments(request.ArgumentsJson),
            Retries = request.Retries,
            RetryIntervals = Intervals(request.RetryIntervalsSeconds)
        };

        var created = Check(await _timeManager.AddAsync(ticker, CancellationToken.None), "schedule the job");
        return created.Id.ToString();
    }

    async Task IOneTimeJobs.UpdateAsync(string id, OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        EnsureFunctionExists(request.Function);
        var ticker = await _store.GetTimeTickerById(ParseId(id), cancellationToken) ?? throw new NotFoundException("Job not found.");
        if (ticker.Status != TickerStatus.Idle)
        {
            throw new JobPilotValidationException("Only jobs that haven't started can be edited.");
        }

        ticker.Function = request.Function;
        ticker.Description = request.Description ?? string.Empty;
        ticker.ExecutionTime = (request.RunAt ?? DateTimeOffset.UtcNow).UtcDateTime;
        ticker.Request = EncodeArguments(request.ArgumentsJson);
        ticker.Retries = request.Retries;
        ticker.RetryIntervals = Intervals(request.RetryIntervalsSeconds);
        Check(await _timeManager.UpdateAsync(ticker, CancellationToken.None), "update the job");
    }

    async Task<int> IOneTimeJobs.DeleteAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var requested = ids.Select(id => ParseId(id)).Distinct().ToList();
        if (requested.Count == 0)
        {
            return 0;
        }

        // Chain steps reference their parent, so a job is deleted together with the steps after it.
        var guids = await WithDescendantsAsync(requested, cancellationToken);

        foreach (var guid in guids)
        {
            TickerCancellationTokenManager.RequestTickerCancellationById(guid);
        }

        var result = await _timeManager.DeleteBatchAsync(guids, cancellationToken);
        if (!result.IsSucceeded)
        {
            throw new JobPilotException("OpenTicker could not delete the jobs: " + result.Exception?.Message, result.Exception);
        }

        return requested.Count;
    }

    private async Task<List<Guid>> WithDescendantsAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        var all = new HashSet<Guid>(ids);
        var frontier = ids.Select(id => (Guid?)id).ToList();
        for (var depth = 0; depth < MaxChainSteps + 2 && frontier.Count > 0; depth++)
        {
            var parents = frontier;
            var children = await _store.TimeTickersQuery().AsNoTracking().Where(t => parents.Contains(t.ParentId)).ToArrayAsync(cancellationToken);
            frontier = children.Where(c => all.Add(c.Id)).Select(c => (Guid?)c.Id).ToList();
        }

        return all.ToList();
    }

    Task<bool> IOneTimeJobs.CancelAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(TickerCancellationTokenManager.RequestTickerCancellationById(ParseId(id)));

    async Task<string> IOneTimeJobs.RetryAsync(string id, CancellationToken cancellationToken)
    {
        var source = await _store.GetTimeTickerById(ParseId(id), cancellationToken) ?? throw new NotFoundException("Job not found.");
        EnsureFunctionExists(source.Function);
        var copy = new TTime
        {
            Function = source.Function,
            Description = source.Description,
            ExecutionTime = null,
            Request = source.Request,
            Retries = source.Retries,
            RetryIntervals = source.RetryIntervals
        };

        var created = Check(await _timeManager.AddAsync(copy, CancellationToken.None), "retry the job");
        return created.Id.ToString();
    }

    private static ITickerQueryable<TTime> FilterTime(ITickerQueryable<TTime> q, QueryBase query)
    {
        if (query.AllowedFunctions is { } allowed)
        {
            var list = allowed.ToList();
            q = q.Where(t => list.Contains(t.Function));
        }

        if (query.Functions is { Count: > 0 } functions)
        {
            var list = functions.ToList();
            q = q.Where(t => list.Contains(t.Function));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = Guid.TryParse(term, out var guid)
                ? q.Where(t => t.Id == guid)
                : q.Where(t => t.Function.Contains(term) || (t.Description != null && t.Description.Contains(term)));
        }

        return q;
    }

    internal JobSummary ToSummary(TTime t, bool isChainRoot)
    {
        var status = ToJobStatus(t.Status);
        var (error, _) = ParseError(t.ExceptionMessage);
        var finished = IsFinished(t.Status) && t.Status != TickerStatus.Skipped;
        var duration = Duration(t.ElapsedTime);
        if (status == JobStatus.Running && t.LockedAt is { } locked)
        {
            duration = DateTimeOffset.UtcNow - Utc(locked);
        }

        DateTimeOffset? started = t.LockedAt is null ? null : Utc(t.LockedAt.Value);
        DateTimeOffset? finishedAt = finished ? Utc(t.ExecutedAt) : null;
        if (started is null && finishedAt is not null && duration is not null)
        {
            started = finishedAt - duration;
        }

        var attempts = t.Status switch
        {
            TickerStatus.Idle or TickerStatus.Queued or TickerStatus.Skipped => t.RetryCount,
            _ => t.RetryCount + 1
        };

        return new JobSummary(
            t.Id.ToString(),
            t.Function,
            string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
            status,
            Utc(t.ExecutionTime),
            started,
            finishedAt,
            duration,
            attempts,
            t.Retries + 1,
            status == JobStatus.Skipped ? t.SkippedReason : error,
            string.IsNullOrWhiteSpace(t.LockHolder) ? null : t.LockHolder,
            isChainRoot,
            t.ParentId?.ToString());
    }

    private JobDetail ToDetail(TTime t, bool isChainRoot)
    {
        var (_, stack) = ParseError(t.ExceptionMessage);
        return new JobDetail(
            ToSummary(t, isChainRoot),
            DecodeArguments(t.Request),
            Intervals(t.RetryIntervals),
            t.SkippedReason,
            stack,
            Utc(t.CreatedAt),
            Utc(t.UpdatedAt));
    }
}

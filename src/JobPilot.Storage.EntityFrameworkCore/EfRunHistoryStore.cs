using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Storage;

/// <summary>Singleton: each call uses its own scope, because schedulers write from many threads at once.</summary>
internal sealed class EfRunHistoryStore : IRunHistoryStore
{
    private static readonly JobStatus[] Finished = { JobStatus.Succeeded, JobStatus.Failed, JobStatus.Cancelled, JobStatus.Skipped };

    private readonly IServiceScopeFactory _scopes;

    public EfRunHistoryStore(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
    }

    public Task SaveAsync(RunRecord run, CancellationToken cancellationToken = default) => WithDbAsync(async db =>
    {
        run.UpdatedAt = DateTimeOffset.UtcNow;
        db.Entry(run).State = await db.Runs.AnyAsync(r => r.Id == run.Id, cancellationToken) ? EntityState.Modified : EntityState.Added;
        return await db.SaveChangesAsync(cancellationToken);
    });

    public Task<RunRecord?> FindAsync(string provider, string id, CancellationToken cancellationToken = default) =>
        WithDbAsync(db => db.Runs.AsNoTracking().FirstOrDefaultAsync(r => r.Provider == provider && r.Id == id, cancellationToken));

    public Task<(IReadOnlyList<RunRecord> Items, int TotalCount)> QueryAsync(string provider, RunHistoryQuery query,
        CancellationToken cancellationToken = default) => WithDbAsync<(IReadOnlyList<RunRecord>, int)>(async db =>
    {
        var q = Scoped(db, provider, query.AllowedFunctions);
        if (query.Kind == RunKind.OneTime)
        {
            q = q.Where(r => r.RecurringJobId == null);
        }
        else if (query.Kind == RunKind.Recurring)
        {
            q = q.Where(r => r.RecurringJobId != null);
        }

        if (query.RecurringJobId is { } recurringId)
        {
            q = q.Where(r => r.RecurringJobId == recurringId);
        }

        if (query.Status is { } status)
        {
            q = q.Where(r => r.Status == status);
        }

        if (query.Functions is { Count: > 0 } functions)
        {
            var list = functions.ToList();
            q = q.Where(r => list.Contains(r.Function));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(r => r.Id == term || r.Function.Contains(term) || (r.Description != null && r.Description.Contains(term)));
        }

        if (query.ScheduledFrom is { } from)
        {
            q = q.Where(r => r.ScheduledFor >= from);
        }

        if (query.ScheduledTo is { } to)
        {
            q = q.Where(r => r.ScheduledFor < to);
        }

        var total = await q.CountAsync(cancellationToken);
        var items = query.Take <= 0
            ? new List<RunRecord>()
            : await q.OrderByDescending(r => r.ScheduledFor).ThenByDescending(r => r.Id).Skip(query.Skip).Take(query.Take).ToListAsync(cancellationToken);
        return (items, total);
    });

    public Task<IReadOnlyDictionary<string, IReadOnlyList<RunRecord>>> GetRecentAsync(string provider, IReadOnlyCollection<string> recurringJobIds, int count,
        CancellationToken cancellationToken = default) => WithDbAsync<IReadOnlyDictionary<string, IReadOnlyList<RunRecord>>>(async db =>
    {
        var result = new Dictionary<string, IReadOnlyList<RunRecord>>(StringComparer.Ordinal);
        foreach (var id in recurringJobIds)
        {
            result[id] = await db.Runs.AsNoTracking()
                .Where(r => r.Provider == provider && r.RecurringJobId == id && Finished.Contains(r.Status))
                .OrderByDescending(r => r.ScheduledFor).Take(count).ToListAsync(cancellationToken);
        }

        return result;
    });

    public Task<IReadOnlyDictionary<JobStatus, int>> CountByStatusAsync(string provider, TimeRange? finishedIn, IReadOnlyCollection<string>? allowedFunctions,
        CancellationToken cancellationToken = default) => WithDbAsync<IReadOnlyDictionary<JobStatus, int>>(async db =>
    {
        var q = Scoped(db, provider, allowedFunctions);
        if (finishedIn is not null)
        {
            var (from, to) = (finishedIn.From, finishedIn.To);
            q = q.Where(r => r.FinishedAt >= from && r.FinishedAt < to);
        }

        return await q.GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
    });

    public Task<int> DeleteAsync(string provider, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) => WithDbAsync(db =>
    {
        var list = ids.ToList();
        return db.Runs.Where(r => r.Provider == provider && list.Contains(r.Id)).ExecuteDeleteAsync(cancellationToken);
    });

    public Task<string> GetChangeTokenAsync(string provider, CancellationToken cancellationToken = default) => WithDbAsync(async db =>
    {
        var q = db.Runs.AsNoTracking().Where(r => r.Provider == provider);
        var last = await q.OrderByDescending(r => r.UpdatedAt).Select(r => (DateTimeOffset?)r.UpdatedAt).FirstOrDefaultAsync(cancellationToken);
        return $"{last?.UtcTicks}:{await q.CountAsync(cancellationToken)}";
    });

    public Task<int> FailInterruptedAsync(string provider, string worker, string error, CancellationToken cancellationToken = default) => WithDbAsync(async db =>
    {
        var now = DateTimeOffset.UtcNow;
        var runs = await db.Runs.Where(r => r.Provider == provider && r.Worker == worker && r.Status == JobStatus.Running).ToListAsync(cancellationToken);
        foreach (var run in runs)
        {
            run.Status = JobStatus.Failed;
            run.Error = error;
            run.FinishedAt = now;
            run.UpdatedAt = now;
        }

        return await db.SaveChangesAsync(cancellationToken);
    });

    public Task<int> PruneAsync(DateTimeOffset before, CancellationToken cancellationToken = default) =>
        WithDbAsync(db => db.Runs.Where(r => r.CreatedAt < before).ExecuteDeleteAsync(cancellationToken));

    private static IQueryable<RunRecord> Scoped(JobPilotDbContext db, string provider, IReadOnlyCollection<string>? allowedFunctions)
    {
        var q = db.Runs.AsNoTracking().Where(r => r.Provider == provider);
        if (allowedFunctions is not null)
        {
            var allowed = allowedFunctions.ToList();
            q = q.Where(r => allowed.Contains(r.Function));
        }

        return q;
    }

    private async Task<T> WithDbAsync<T>(Func<JobPilotDbContext, Task<T>> action)
    {
        await using var scope = _scopes.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<JobPilotDbContext>());
    }
}

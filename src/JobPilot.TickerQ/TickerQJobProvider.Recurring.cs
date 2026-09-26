using JobPilot.Jobs;
using JobPilot.Providers;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Models;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;
using static JobPilot.TickerQ.TickerQMapping;

namespace JobPilot.TickerQ;

public sealed partial class TickerQJobProvider<TTime, TCron>
{
    private const int RecentRunCount = 10;

    async Task<PagedResult<RecurringJobSummary>> IRecurringJobs.QueryAsync(RecurringJobQuery query, CancellationToken cancellationToken)
    {
        var q = _store.CronTickersQuery().AsNoTracking();
        if (query.AllowedFunctions is { } allowed)
        {
            var list = allowed.ToList();
            q = q.Where(c => list.Contains(c.Function));
        }

        if (query.Functions is { Count: > 0 } functions)
        {
            var list = functions.ToList();
            q = q.Where(c => list.Contains(c.Function));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(c => c.Function.Contains(term) || (c.Description != null && c.Description.Contains(term)));
        }

        if (query.IsEnabled is { } enabled)
        {
            q = q.Where(c => c.IsEnabled == enabled);
        }

        var page = await q.OrderBy(c => c.Function).ToPaginatedAsync(query.SafePage, query.SafePageSize, cancellationToken);
        var crons = page.Items.ToList();
        var recent = await GetRecentRunsAsync(crons.Select(c => c.Id).ToList(), cancellationToken);
        var now = DateTimeOffset.UtcNow;
        return new PagedResult<RecurringJobSummary>(
            crons.Select(c => ToRecurringSummary(c, recent.GetValueOrDefault(c.Id) ?? new List<CronTickerOccurrenceEntity<TCron>>(), now)).ToList(),
            page.TotalCount, page.PageNumber, page.PageSize);
    }

    async Task<RecurringJobDetail?> IRecurringJobs.GetAsync(string id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var guid))
        {
            return null;
        }

        var cron = await _store.CronTickersQuery().AsNoTracking().Where(c => c.Id == guid).FirstOrDefaultAsync(cancellationToken);
        if (cron is null)
        {
            return null;
        }

        var recent = await GetRecentRunsAsync(new List<Guid> { guid }, cancellationToken);
        return new RecurringJobDetail(
            ToRecurringSummary(cron, recent.GetValueOrDefault(guid) ?? new List<CronTickerOccurrenceEntity<TCron>>(), DateTimeOffset.UtcNow),
            DecodeArguments(cron.Request),
            Intervals(cron.RetryIntervals),
            Utc(cron.CreatedAt),
            Utc(cron.UpdatedAt));
    }

    async Task<string> IRecurringJobs.CreateAsync(RecurringJobRequest request, CancellationToken cancellationToken)
    {
        EnsureFunctionExists(request.Function);
        var cron = new TCron
        {
            Id = Guid.NewGuid(),
            Function = request.Function,
            Description = request.Description ?? string.Empty,
            Expression = Cron.Normalize(request.Cron),
            Request = EncodeArguments(request.ArgumentsJson),
            Retries = request.Retries,
            RetryIntervals = Intervals(request.RetryIntervalsSeconds),
            IsEnabled = request.IsEnabled
        };

        var created = Check(await _cronManager.AddAsync(cron, CancellationToken.None), "create the recurring job");
        return created.Id.ToString();
    }

    async Task IRecurringJobs.UpdateAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken)
    {
        EnsureFunctionExists(request.Function);
        var guid = ParseId(id, "Recurring job");
        var cron = await _store.GetCronTickerById(guid, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        var wasEnabled = cron.IsEnabled;
        cron.Function = request.Function;
        cron.Description = request.Description ?? string.Empty;
        cron.Expression = Cron.Normalize(request.Cron);
        cron.Request = EncodeArguments(request.ArgumentsJson);
        cron.Retries = request.Retries;
        cron.RetryIntervals = Intervals(request.RetryIntervalsSeconds);
        cron.IsEnabled = request.IsEnabled;
        Check(await _cronManager.UpdateAsync(cron, CancellationToken.None), "update the recurring job");
        await AfterEnabledChangeAsync(guid, wasEnabled, request.IsEnabled, cancellationToken);
    }

    async Task IRecurringJobs.SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken)
    {
        var guid = ParseId(id, "Recurring job");
        var cron = await _store.GetCronTickerById(guid, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        if (cron.IsEnabled == enabled)
        {
            return;
        }

        cron.IsEnabled = enabled;
        Check(await _cronManager.UpdateAsync(cron, CancellationToken.None), enabled ? "resume the recurring job" : "pause the recurring job");
        await AfterEnabledChangeAsync(guid, !enabled, enabled, cancellationToken);
    }

    /// <summary>
    /// Pausing removes runs TickerQ already planned but hasn't started, so nothing more runs until it's resumed.
    /// Resuming lets the scheduler plan the next run again.
    /// </summary>
    private async Task AfterEnabledChangeAsync(Guid id, bool wasEnabled, bool isEnabled, CancellationToken cancellationToken)
    {
        if (wasEnabled == isEnabled)
        {
            return;
        }

        if (!isEnabled)
        {
            var pending = await _store.CronTickerOccurrencesQuery().AsNoTracking()
                .Where(o => o.CronTickerId == id && o.Status == TickerStatus.Idle)
                .ToArrayAsync(cancellationToken);
            if (pending.Length > 0)
            {
                await _store.RemoveCronTickerOccurrences(pending.Select(o => o.Id).ToArray(), cancellationToken);
            }
        }

        _host.Restart();
    }

    /// <summary>
    /// Runs a recurring job now, the way TickerQ's own dashboard does: insert a run, claim it, and hand it straight
    /// to the dispatcher. Falls back to waking the scheduler when this node doesn't run jobs itself.
    /// </summary>
    async Task IRecurringJobs.TriggerAsync(string id, CancellationToken cancellationToken)
    {
        var guid = ParseId(id, "Recurring job");
        var cron = await _store.GetCronTickerById(guid, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        EnsureFunctionExists(cron.Function);
        var now = DateTime.UtcNow;
        var occurrence = new CronTickerOccurrenceEntity<TCron>
        {
            Id = Guid.NewGuid(),
            CronTickerId = guid,
            Status = TickerStatus.Idle,
            ExecutionTime = now,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _store.InsertCronTickerOccurrences(new[] { occurrence }, cancellationToken);

        if (_dispatcher is { IsEnabled: true })
        {
            var acquired = await _store.AcquireImmediateCronOccurrencesAsync(new[] { occurrence.Id }, CancellationToken.None);
            if (acquired.Length > 0)
            {
                var context = new InternalFunctionContext
                {
                    ParentId = guid,
                    FunctionName = cron.Function,
                    TickerId = occurrence.Id,
                    Type = TickerType.CronTickerOccurrence,
                    Retries = cron.Retries,
                    RetryIntervals = cron.RetryIntervals,
                    ExecutionTime = acquired[0].ExecutionTime
                };

                if (TickerFunctionProvider.TickerFunctions.TryGetValue(cron.Function, out var function))
                {
                    context.CachedDelegate = function.Delegate;
                    context.CachedPriority = function.Priority;
                    context.CachedMaxConcurrency = function.MaxConcurrency;
                }

                await _dispatcher.DispatchAsync(new[] { context }, CancellationToken.None);
                return;
            }
        }

        _host.RestartIfNeeded(now);
    }

    async Task IRecurringJobs.DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var result = await _cronManager.DeleteAsync(ParseId(id, "Recurring job"), cancellationToken);
        if (!result.IsSucceeded)
        {
            throw new JobPilotException("TickerQ could not delete the recurring job: " + result.Exception?.Message, result.Exception);
        }
    }

    async Task<PagedResult<RecurringRun>> IRecurringJobs.QueryRunsAsync(string id, RunQuery query, CancellationToken cancellationToken)
    {
        var guid = ParseId(id, "Recurring job");
        var q = _store.CronTickerOccurrencesQuery().AsNoTracking().Where(o => o.CronTickerId == guid);
        if (query.Status is { } status)
        {
            var statuses = ToTickerStatuses(status);
            q = q.Where(o => statuses.Contains(o.Status));
        }

        var page = await q.OrderByDescending(o => o.ExecutionTime).ToPaginatedAsync(query.SafePage, query.SafePageSize, cancellationToken);
        return Page(page, ToRun);
    }

    async Task<string?> IRecurringJobs.GetRunFunctionAsync(string runId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(runId, out var guid))
        {
            return null;
        }

        var run = await _store.CronTickerOccurrencesQuery().AsNoTracking().WithRelated(TickerRelation.CronTicker)
            .Where(o => o.Id == guid).FirstOrDefaultAsync(cancellationToken);
        return run?.CronTicker?.Function;
    }

    async Task IRecurringJobs.DeleteRunAsync(string runId, CancellationToken cancellationToken) =>
        await _store.RemoveCronTickerOccurrences(new[] { ParseId(runId, "Run") }, cancellationToken);

    /// <summary>Recent finished runs for many recurring jobs in one query (plus a small top-up for rarely-run jobs).</summary>
    private async Task<Dictionary<Guid, List<CronTickerOccurrenceEntity<TCron>>>> GetRecentRunsAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        var result = ids.ToDictionary(id => id, _ => new List<CronTickerOccurrenceEntity<TCron>>());
        if (ids.Count == 0)
        {
            return result;
        }

        var finished = Finished;
        var batch = await _store.CronTickerOccurrencesQuery().AsNoTracking()
            .Where(o => ids.Contains(o.CronTickerId) && finished.Contains(o.Status))
            .OrderByDescending(o => o.ExecutionTime)
            .Take(ids.Count * RecentRunCount * 3)
            .ToArrayAsync(cancellationToken);

        foreach (var run in batch)
        {
            if (result[run.CronTickerId].Count < RecentRunCount)
            {
                result[run.CronTickerId].Add(run);
            }
        }

        foreach (var id in ids.Where(id => result[id].Count < RecentRunCount && batch.Length >= ids.Count * RecentRunCount * 3))
        {
            var own = await _store.CronTickerOccurrencesQuery().AsNoTracking()
                .Where(o => o.CronTickerId == id && finished.Contains(o.Status))
                .OrderByDescending(o => o.ExecutionTime).Take(RecentRunCount).ToArrayAsync(cancellationToken);
            result[id] = own.ToList();
        }

        return result;
    }

    private RecurringJobSummary ToRecurringSummary(TCron cron, List<CronTickerOccurrenceEntity<TCron>> recent, DateTimeOffset now)
    {
        var last = recent.FirstOrDefault();
        return new RecurringJobSummary(
            cron.Id.ToString(),
            cron.Function,
            string.IsNullOrWhiteSpace(cron.Description) ? null : cron.Description,
            cron.Expression,
            cron.IsEnabled,
            cron.IsEnabled && !IsSystemPaused(cron) ? Cron.NextOne(cron.Expression, now, Descriptor.ScheduleTimeZone) : null,
            last is null ? null : Utc(last.ExecutedAt ?? last.ExecutionTime),
            last is null ? null : ToJobStatus(last.Status),
            recent.Select(r => ToJobStatus(r.Status)).Reverse().ToList(),
            cron.Retries,
            IsSystemPaused(cron));
    }

    /// <summary>TickerQ 10.4+ can pause a cron ticker itself; the scheduler skips it until that flag clears.</summary>
    private static bool IsSystemPaused(TCron cron)
    {
#if NET10_0_OR_GREATER
        return cron.IsSystemPaused;
#else
        return false;
#endif
    }

    private static RecurringRun ToRun(CronTickerOccurrenceEntity<TCron> o)
    {
        var (error, _) = ParseError(o.ExceptionMessage);
        var status = ToJobStatus(o.Status);
        var duration = Duration(o.ElapsedTime);
        if (status == JobStatus.Running && o.LockedAt is { } locked)
        {
            duration = DateTimeOffset.UtcNow - Utc(locked);
        }

        return new RecurringRun(
            o.Id.ToString(),
            o.CronTickerId.ToString(),
            status,
            Utc(o.ExecutionTime),
            Utc(o.LockedAt),
            duration,
            status is JobStatus.Scheduled or JobStatus.Queued or JobStatus.Skipped ? o.RetryCount : o.RetryCount + 1,
            error,
            o.SkippedReason,
            string.IsNullOrWhiteSpace(o.LockHolder) ? null : o.LockHolder);
    }
}

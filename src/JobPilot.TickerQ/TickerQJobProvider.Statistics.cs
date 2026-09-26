using JobPilot.Jobs;
using JobPilot.Providers;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;
using static JobPilot.TickerQ.TickerQMapping;

namespace JobPilot.TickerQ;

public sealed partial class TickerQJobProvider<TTime, TCron>
{
    private ITickerQueryable<TTime> Times(IReadOnlyCollection<string>? allowed)
    {
        var q = _store.TimeTickersQuery().AsNoTracking();
        if (allowed is not null)
        {
            var list = allowed.ToList();
            q = q.Where(t => list.Contains(t.Function));
        }

        return q;
    }

    private ITickerQueryable<CronTickerOccurrenceEntity<TCron>> Runs(IReadOnlyCollection<string>? allowed)
    {
        var q = _store.CronTickerOccurrencesQuery().AsNoTracking();
        if (allowed is not null)
        {
            var list = allowed.ToList();
            q = q.Where(o => list.Contains(o.CronTicker.Function));
        }

        return q;
    }

    public async Task<StatsSummary> GetSummaryAsync(TimeRange range, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var from = range.From.UtcDateTime;
        var to = range.To.UtcDateTime;

        async Task<int> Finished(TickerStatus status) =>
            await Times(allowedFunctions).Where(t => t.Status == status && t.ExecutedAt >= from && t.ExecutedAt < to).CountAsync(cancellationToken) +
            await Runs(allowedFunctions).Where(o => o.Status == status && o.ExecutedAt >= from && o.ExecutedAt < to).CountAsync(cancellationToken);

        async Task<int> Current(TickerStatus status) =>
            await Times(allowedFunctions).Where(t => t.Status == status).CountAsync(cancellationToken) +
            await Runs(allowedFunctions).Where(o => o.Status == status).CountAsync(cancellationToken);

        var counts = new StatusCounts(
            Scheduled: await Times(allowedFunctions).Where(t => t.Status == TickerStatus.Idle && t.ExecutionTime != null).CountAsync(cancellationToken),
            Queued: await Current(TickerStatus.Queued),
            Running: await Current(TickerStatus.InProgress),
            Succeeded: await Finished(TickerStatus.Done) + await Finished(TickerStatus.DueDone),
            Failed: await Finished(TickerStatus.Failed),
            Cancelled: await Finished(TickerStatus.Cancelled),
            Skipped: await Finished(TickerStatus.Skipped));

        var running = await GetRunningAsync(allowedFunctions, cancellationToken);
        var longest = running.Where(r => r.Duration is not null).Select(r => r.Duration!.Value).DefaultIfEmpty().Max();

        var now = DateTime.UtcNow;
        var inAnHour = now.AddHours(1);
        var oneTimeNextHour = await Times(allowedFunctions)
            .Where(t => t.Status == TickerStatus.Idle && t.ExecutionTime >= now && t.ExecutionTime < inAnHour).CountAsync(cancellationToken);

        var recurringNextHour = 0;
        foreach (var cron in await EnabledCronsAsync(allowedFunctions, cancellationToken))
        {
            recurringNextHour += Cron.Next(cron.Expression, now, Descriptor.ScheduleTimeZone, 3600)
                .TakeWhile(t => t.UtcDateTime < inAnHour).Count();
        }

        return new StatsSummary(counts, longest == TimeSpan.Zero ? null : longest, recurringNextHour, oneTimeNextHour);
    }

    public async Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo timeZone, IReadOnlyCollection<string>? allowedFunctions,
        CancellationToken cancellationToken = default)
    {
        var todayLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).Date;
        var buckets = new List<TimelineBucket>(days);
        for (var i = days - 1; i >= 0; i--)
        {
            var dayLocal = todayLocal.AddDays(-i);
            var start = new DateTimeOffset(dayLocal, timeZone.GetUtcOffset(dayLocal));
            var end = new DateTimeOffset(dayLocal.AddDays(1), timeZone.GetUtcOffset(dayLocal.AddDays(1)));
            var from = start.UtcDateTime;
            var to = end.UtcDateTime;

            async Task<int> Count(List<TickerStatus> statuses) =>
                await Times(allowedFunctions).Where(t => statuses.Contains(t.Status) && t.ExecutedAt >= from && t.ExecutedAt < to).CountAsync(cancellationToken) +
                await Runs(allowedFunctions).Where(o => statuses.Contains(o.Status) && o.ExecutedAt >= from && o.ExecutedAt < to).CountAsync(cancellationToken);

            buckets.Add(new TimelineBucket(
                start,
                await Count(new List<TickerStatus> { TickerStatus.Done, TickerStatus.DueDone }),
                await Count(new List<TickerStatus> { TickerStatus.Failed }),
                await Count(new List<TickerStatus> { TickerStatus.Cancelled, TickerStatus.Skipped })));
        }

        return buckets;
    }

    public async Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var oneTime = await Times(allowedFunctions)
            .Where(t => t.Status == TickerStatus.Idle && t.ExecutionTime != null && t.ExecutionTime >= now && t.ParentId == null)
            .OrderBy(t => t.ExecutionTime).Take(count).ToArrayAsync(cancellationToken);

        var runs = oneTime.Select(t => new UpcomingRun(t.Id.ToString(), t.Function, false, Utc(t.ExecutionTime!.Value))).ToList();
        foreach (var cron in await EnabledCronsAsync(allowedFunctions, cancellationToken))
        {
            runs.AddRange(Cron.Next(cron.Expression, now, Descriptor.ScheduleTimeZone, count)
                .Select(at => new UpcomingRun(cron.Id.ToString(), cron.Function, true, at)));
        }

        return runs.OrderBy(r => r.At).ThenBy(r => r.Function, StringComparer.Ordinal).Take(count).ToList();
    }

    public async Task<IReadOnlyList<JobSummary>> GetRunningAsync(IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var times = await Times(allowedFunctions).Where(t => t.Status == TickerStatus.InProgress).Take(50).ToArrayAsync(cancellationToken);
        var runs = await Runs(allowedFunctions).WithRelated(TickerRelation.CronTicker).Where(o => o.Status == TickerStatus.InProgress).Take(50)
            .ToArrayAsync(cancellationToken);

        return times.Select(t => ToSummary(t, false))
            .Concat(runs.Select(RunAsSummary))
            .OrderByDescending(s => s.Duration ?? TimeSpan.Zero)
            .ToList();
    }

    public async Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken = default)
    {
        var times = await Times(allowedFunctions).Where(t => t.Status == TickerStatus.Failed)
            .OrderByDescending(t => t.ExecutedAt).Take(count).ToArrayAsync(cancellationToken);
        var runs = await Runs(allowedFunctions).WithRelated(TickerRelation.CronTicker).Where(o => o.Status == TickerStatus.Failed)
            .OrderByDescending(o => o.ExecutedAt).Take(count).ToArrayAsync(cancellationToken);

        return times.Select(t => ToSummary(t, false))
            .Concat(runs.Select(RunAsSummary))
            .OrderByDescending(s => s.FinishedAt ?? s.ScheduledFor)
            .Take(count)
            .ToList();
    }

    public async Task<string> GetChangeTokenAsync(CancellationToken cancellationToken = default)
    {
        var lastTime = await _store.TimeTickersQuery().AsNoTracking().OrderByDescending(t => t.UpdatedAt).Take(1).FirstOrDefaultAsync(cancellationToken);
        var lastRun = await _store.CronTickerOccurrencesQuery().AsNoTracking().OrderByDescending(o => o.UpdatedAt).Take(1).FirstOrDefaultAsync(cancellationToken);
        var lastCron = await _store.CronTickersQuery().AsNoTracking().OrderByDescending(c => c.UpdatedAt).Take(1).FirstOrDefaultAsync(cancellationToken);
        var timeCount = await _store.TimeTickersQuery().AsNoTracking().CountAsync(cancellationToken);
        var runCount = await _store.CronTickerOccurrencesQuery().AsNoTracking().CountAsync(cancellationToken);
        var cronCount = await _store.CronTickersQuery().AsNoTracking().CountAsync(cancellationToken);
        return string.Join('|',
            lastTime?.UpdatedAt.Ticks, lastRun?.UpdatedAt.Ticks, lastCron?.UpdatedAt.Ticks,
            timeCount, runCount, cronCount, _host.IsRunning);
    }

    private async Task<IReadOnlyList<TCron>> EnabledCronsAsync(IReadOnlyCollection<string>? allowed, CancellationToken cancellationToken)
    {
#if NET10_0_OR_GREATER
        var q = _store.CronTickersQuery().AsNoTracking().Where(c => c.IsEnabled && !c.IsSystemPaused);
#else
        var q = _store.CronTickersQuery().AsNoTracking().Where(c => c.IsEnabled);
#endif
        if (allowed is not null)
        {
            var list = allowed.ToList();
            q = q.Where(c => list.Contains(c.Function));
        }

        return await q.Take(500).ToArrayAsync(cancellationToken);
    }

    private static JobSummary RunAsSummary(CronTickerOccurrenceEntity<TCron> o)
    {
        var run = ToRun(o);
        return new JobSummary(
            o.Id.ToString(),
            o.CronTicker?.Function ?? "(recurring job)",
            o.CronTicker?.Description,
            run.Status,
            run.ScheduledFor,
            run.StartedAt,
            IsFinished(o.Status) ? Utc(o.ExecutedAt) : null,
            run.Duration,
            run.Attempts,
            (o.CronTicker?.Retries ?? 0) + 1,
            run.Error,
            run.Worker,
            false,
            "recurring:" + o.CronTickerId);
    }
}

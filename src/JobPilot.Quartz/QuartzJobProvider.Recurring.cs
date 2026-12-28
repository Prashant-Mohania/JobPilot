using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal sealed partial class QuartzJobProvider
{
    private const int RecentRunCount = 10;

    async Task<PagedResult<RecurringJobSummary>> IRecurringJobs.QueryAsync(RecurringJobQuery query, CancellationToken cancellationToken)
    {
        var matches = (await GetPlannedAsync(recurring: true, query.AllowedFunctions, cancellationToken))
            .Where(p => Matches(p, query) && (query.IsEnabled is null || p.IsEnabled == query.IsEnabled))
            .OrderBy(p => p.Function, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();
        var page = matches.Skip((query.SafePage - 1) * query.SafePageSize).Take(query.SafePageSize).ToList();
        var recent = await _history.GetRecentAsync(Key, page.Select(p => p.Id).ToList(), RecentRunCount, cancellationToken);
        return new PagedResult<RecurringJobSummary>(page.Select(p => ToRecurringSummary(p, recent[p.Id])).ToList(), matches.Count, query.SafePage, query.SafePageSize);
    }

    async Task<RecurringJobDetail?> IRecurringJobs.GetAsync(string id, CancellationToken cancellationToken)
    {
        if (await FindRecurringAsync(id, cancellationToken) is not { } planned)
        {
            return null;
        }

        var recent = await _history.GetRecentAsync(Key, new[] { id }, RecentRunCount, cancellationToken);
        return new RecurringJobDetail(ToRecurringSummary(planned, recent[id]), planned.ArgumentsJson, Array.Empty<int>(), null, null);
    }

    async Task<string> IRecurringJobs.CreateAsync(RecurringJobRequest request, CancellationToken cancellationToken)
    {
        var cron = QuartzCron.ToQuartz(request.Cron);
        var data = QuartzMapping.ToJobData(request.ArgumentsJson);
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var trigger = TriggerBuilder.Create()
            .WithIdentity(Guid.NewGuid().ToString(), QuartzMapping.RecurringGroup)
            .ForJob(await EnsureJobAsync(scheduler, request.Function, cancellationToken))
            .WithDescription(Blank(request.Description))
            .UsingJobData(data)
            .WithCronSchedule(cron, s => s.InTimeZone(_options.ScheduleTimeZone).WithMisfireHandlingInstructionDoNothing())
            .Build();
        await scheduler.ScheduleJob(trigger, CancellationToken.None);
        if (!request.IsEnabled)
        {
            await scheduler.PauseTrigger(trigger.Key, CancellationToken.None);
        }

        return QuartzMapping.ToId(trigger.Key);
    }

    async Task IRecurringJobs.UpdateAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken)
    {
        var planned = await FindRecurringAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        var cron = QuartzCron.ToQuartz(request.Cron);
        var data = QuartzMapping.ToJobData(request.ArgumentsJson);
        var old = planned.Trigger;
        var scheduler = await GetSchedulerAsync(cancellationToken);

        var job = old.JobKey;
        if (request.Function != planned.Function)
        {
            if (old.Key.Group != QuartzMapping.RecurringGroup)
            {
                throw new JobPilotValidationException("This schedule belongs to a job defined in code, so its function can't be changed here.");
            }

            job = await EnsureJobAsync(scheduler, request.Function, cancellationToken);
        }

        // An unchanged schedule keeps its exact Quartz expression, time zone and misfire rule.
        var oldCron = old as ICronTrigger;
        if (oldCron is not null && QuartzCron.TryFromQuartz(oldCron.CronExpressionString ?? string.Empty, out var shown) && shown == Cron.Normalize(request.Cron))
        {
            cron = oldCron.CronExpressionString!;
        }

        var builder = TriggerBuilder.Create()
            .WithIdentity(old.Key)
            .ForJob(job)
            .WithDescription(Blank(request.Description))
            .WithPriority(old.Priority)
            .ModifiedByCalendar(old.CalendarName)
            .UsingJobData(data)
            .EndAt(old.EndTimeUtc)
            .WithCronSchedule(cron, s =>
            {
                s.InTimeZone(oldCron?.TimeZone ?? _options.ScheduleTimeZone);
                switch (oldCron?.MisfireInstruction)
                {
                    case null:
                    case MisfireInstruction.CronTrigger.DoNothing:
                        s.WithMisfireHandlingInstructionDoNothing();
                        break;
                    case MisfireInstruction.IgnoreMisfirePolicy:
                        s.WithMisfireHandlingInstructionIgnoreMisfires();
                        break;
                    case MisfireInstruction.CronTrigger.FireOnceNow:
                        s.WithMisfireHandlingInstructionFireAndProceed();
                        break;
                }
            });
        if (old.StartTimeUtc > DateTimeOffset.UtcNow)
        {
            builder.StartAt(old.StartTimeUtc);
        }

        var trigger = builder.Build();
        if (job.Equals(old.JobKey))
        {
            await scheduler.RescheduleJob(old.Key, trigger, CancellationToken.None);
        }
        else
        {
            await scheduler.UnscheduleJob(old.Key, CancellationToken.None);
            await scheduler.ScheduleJob(trigger, CancellationToken.None);
        }

        // Replacing a trigger can reset its state.
        if (request.IsEnabled)
        {
            await scheduler.ResumeTrigger(old.Key, CancellationToken.None);
        }
        else
        {
            await scheduler.PauseTrigger(old.Key, CancellationToken.None);
        }
    }

    async Task IRecurringJobs.SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken)
    {
        var planned = await FindRecurringAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        var scheduler = await GetSchedulerAsync(cancellationToken);
        if (enabled)
        {
            await scheduler.ResumeTrigger(planned.Trigger.Key, CancellationToken.None);
        }
        else
        {
            await scheduler.PauseTrigger(planned.Trigger.Key, CancellationToken.None);
        }
    }

    async Task IRecurringJobs.TriggerAsync(string id, CancellationToken cancellationToken)
    {
        var planned = await FindRecurringAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        var data = new JobDataMap((IDictionary<string, object>)planned.Trigger.JobDataMap) { [QuartzMapping.RecurringIdKey] = id };
        var trigger = TriggerBuilder.Create()
            .WithIdentity(Guid.NewGuid().ToString(), QuartzMapping.RunNowGroup)
            .ForJob(planned.Trigger.JobKey)
            .WithDescription(planned.Trigger.Description)
            .UsingJobData(data)
            .StartNow()
            .Build();
        await (await GetSchedulerAsync(cancellationToken)).ScheduleJob(trigger, CancellationToken.None);
    }

    async Task IRecurringJobs.DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var planned = await FindRecurringAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        await (await GetSchedulerAsync(cancellationToken)).UnscheduleJob(planned.Trigger.Key, CancellationToken.None);
    }

    async Task<PagedResult<RecurringRun>> IRecurringJobs.QueryRunsAsync(string id, RunQuery query, CancellationToken cancellationToken)
    {
        var (runs, total) = await _history.QueryAsync(Key, new RunHistoryQuery
        {
            RecurringJobId = id,
            Status = query.Status,
            Skip = (query.SafePage - 1) * query.SafePageSize,
            Take = query.SafePageSize
        }, cancellationToken);
        return new PagedResult<RecurringRun>(runs.Select(QuartzMapping.ToRecurringRun).ToList(), total, query.SafePage, query.SafePageSize);
    }

    async Task<string?> IRecurringJobs.GetRunFunctionAsync(string runId, CancellationToken cancellationToken) =>
        await _history.FindAsync(Key, runId, cancellationToken) is { RecurringJobId: not null } run ? run.Function : null;

    async Task IRecurringJobs.DeleteRunAsync(string runId, CancellationToken cancellationToken)
    {
        if ((await _history.FindAsync(Key, runId, cancellationToken))?.Status == JobStatus.Running)
        {
            throw new JobPilotValidationException("This run hasn't finished yet.");
        }

        await _history.DeleteAsync(Key, new[] { runId }, cancellationToken);
    }

    private async Task<Planned?> FindRecurringAsync(string id, CancellationToken cancellationToken) =>
        await FindAsync(QuartzMapping.ToTriggerKey(id), cancellationToken) is { } planned && QuartzMapping.IsRecurring(planned.Trigger) ? planned : null;

    private RecurringJobSummary ToRecurringSummary(Planned p, IReadOnlyList<RunRecord> recent)
    {
        var (cron, description, zone) = DescribeSchedule(p.Trigger);
        var last = recent.Count > 0 ? recent[0] : null;
        return new RecurringJobSummary(
            p.Id,
            p.Function,
            p.Description,
            cron,
            p.IsEnabled,
            p.IsEnabled ? p.Trigger.GetNextFireTimeUtc() : null,
            last?.FinishedAt ?? last?.ScheduledFor,
            last?.Status,
            recent.Select(r => r.Status).Reverse().ToList(),
            0,
            ScheduleDescription: description,
            TimeZoneId: zone is null || zone.Equals(_options.ScheduleTimeZone) ? null : zone.Id);
    }

    private static (string Cron, string? Description, TimeZoneInfo? Zone) DescribeSchedule(ITrigger trigger)
    {
        switch (trigger)
        {
            case ICronTrigger { CronExpressionString: { } expression } c:
                return QuartzCron.TryFromQuartz(expression, out var cron)
                    ? (cron, null, c.TimeZone)
                    : (expression, QuartzCron.Describe(expression), c.TimeZone);
            case ISimpleTrigger s:
                return (string.Empty, $"Every {Interval(s.RepeatInterval)}{(s.RepeatCount < 0 ? null : $", {s.RepeatCount + 1} times in total")}", null);
            case ICalendarIntervalTrigger i:
                return (string.Empty, $"Every {i.RepeatInterval} {i.RepeatIntervalUnit.ToString().ToLowerInvariant()}{(i.RepeatInterval == 1 ? null : "s")}", i.TimeZone);
            case IDailyTimeIntervalTrigger d:
                return (string.Empty, $"Every {d.RepeatInterval} {d.RepeatIntervalUnit.ToString().ToLowerInvariant()}{(d.RepeatInterval == 1 ? null : "s")} between " +
                                      $"{d.StartTimeOfDay.Hour:00}:{d.StartTimeOfDay.Minute:00} and {d.EndTimeOfDay.Hour:00}:{d.EndTimeOfDay.Minute:00} on set days", d.TimeZone);
            default:
                return (string.Empty, trigger.GetType().Name, null);
        }
    }

    private static string Interval(TimeSpan value)
    {
        var parts = new[] { (value.Days, "d"), (value.Hours, "h"), (value.Minutes, "m"), (value.Seconds, "s"), (value.Milliseconds, "ms") };
        return string.Join(' ', parts.Where(p => p.Item1 > 0).Select(p => $"{p.Item1}{p.Item2}"));
    }
}

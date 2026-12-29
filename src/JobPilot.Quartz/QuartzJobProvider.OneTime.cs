using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;

namespace JobPilot.Quartz;

internal sealed partial class QuartzJobProvider
{
    async Task<PagedResult<JobSummary>> IOneTimeJobs.QueryAsync(JobQuery query, CancellationToken cancellationToken)
    {
        // Jobs still waiting come from the scheduler and are listed first; everything that started comes from the history.
        var waiting = new List<JobSummary>();
        if (query.Status is null or JobStatus.Scheduled)
        {
            waiting = (await GetPlannedAsync(recurring: false, query.AllowedFunctions, cancellationToken))
                .Where(p => Matches(p, query))
                .Select(ToSummary)
                .Where(s => (query.From is null || s.ScheduledFor >= query.From) && (query.To is null || s.ScheduledFor < query.To))
                .OrderByDescending(s => s.ScheduledFor)
                .ToList();
        }

        var skip = (query.SafePage - 1) * query.SafePageSize;
        var page = waiting.Skip(skip).Take(query.SafePageSize).ToList();
        var (runs, total) = await _history.QueryAsync(Key, new RunHistoryQuery
        {
            Kind = RunKind.OneTime,
            Status = query.Status,
            Search = query.Search,
            Functions = query.Functions,
            AllowedFunctions = query.AllowedFunctions,
            ScheduledFrom = query.From,
            ScheduledTo = query.To,
            Skip = Math.Max(0, skip - waiting.Count),
            Take = query.SafePageSize - page.Count
        }, cancellationToken);
        page.AddRange(runs.Select(QuartzMapping.ToSummary));
        return new PagedResult<JobSummary>(page, waiting.Count + total, query.SafePage, query.SafePageSize);
    }

    async Task<JobDetail?> IOneTimeJobs.GetAsync(string id, CancellationToken cancellationToken)
    {
        // A job that has just fired is briefly in neither place: Quartz drops the trigger, then reports the run.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(50, cancellationToken);
            }

            if (await FindOneTimeAsync(id, cancellationToken) is { } planned)
            {
                return new JobDetail(ToSummary(planned), planned.ArgumentsJson, Array.Empty<int>(), null, null, null, null);
            }

            if (await _history.FindAsync(Key, id, cancellationToken) is { } run)
            {
                return new JobDetail(QuartzMapping.ToSummary(run), run.ArgumentsJson, Array.Empty<int>(), null, run.ErrorStackTrace, run.CreatedAt, run.UpdatedAt);
            }
        }

        return null;
    }

    async Task<string> IOneTimeJobs.CreateAsync(OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString();
        await ScheduleOneTimeAsync(id, request, cancellationToken);
        return id;
    }

    async Task IOneTimeJobs.UpdateAsync(string id, OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        var planned = await FindOneTimeAsync(id, cancellationToken) ?? throw new JobPilotValidationException("Only jobs that haven't started can be edited.");
        if (planned.Trigger.Key.Group != QuartzMapping.OneTimeGroup)
        {
            throw new JobPilotValidationException("This job was scheduled in code. Delete it and create a new one to change it.");
        }

        QuartzMapping.ToJobData(request.ArgumentsJson); // validate before removing the old trigger
        var scheduler = await GetSchedulerAsync(cancellationToken);
        await EnsureJobAsync(scheduler, request.Function, cancellationToken);
        if (!await scheduler.UnscheduleJob(planned.Trigger.Key, CancellationToken.None))
        {
            throw new JobPilotValidationException("The job started before it could be changed.");
        }

        await ScheduleOneTimeAsync(id, request, CancellationToken.None);
    }

    async Task<int> IOneTimeJobs.DeleteAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var finished = new List<string>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if ((await _history.FindAsync(Key, id, cancellationToken))?.Status == JobStatus.Running)
            {
                throw new JobPilotValidationException("Stop a running job before you delete it.");
            }

            finished.Add(id);
        }

        var deleted = 0;
        foreach (var id in finished)
        {
            if (await FindOneTimeAsync(id, cancellationToken) is { } planned && await scheduler.UnscheduleJob(planned.Trigger.Key, CancellationToken.None))
            {
                deleted++;
            }
        }

        return deleted + await _history.DeleteAsync(Key, finished, cancellationToken);
    }

    async Task<bool> IOneTimeJobs.CancelAsync(string id, CancellationToken cancellationToken)
    {
        // Interrupt only reaches jobs on this node, and the job has to watch context.CancellationToken.
        var run = await _history.FindAsync(Key, id, cancellationToken);
        return run is { Status: JobStatus.Running, ExecutionId: { } execution } &&
               await (await GetSchedulerAsync(cancellationToken)).Interrupt(execution, CancellationToken.None);
    }

    async Task<string> IOneTimeJobs.RetryAsync(string id, CancellationToken cancellationToken)
    {
        var source = await ((IOneTimeJobs)this).GetAsync(id, cancellationToken) ?? throw new NotFoundException("Job not found.");
        return await ((IOneTimeJobs)this).CreateAsync(new OneTimeJobRequest
        {
            Function = source.Summary.Function,
            Description = source.Summary.Description,
            ArgumentsJson = source.ArgumentsJson
        }, cancellationToken);
    }

    private async Task ScheduleOneTimeAsync(string id, OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        var data = QuartzMapping.ToJobData(request.ArgumentsJson);
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var job = await EnsureJobAsync(scheduler, request.Function, cancellationToken);
        var trigger = TriggerBuilder.Create()
            .WithIdentity(id, QuartzMapping.OneTimeGroup)
            .ForJob(job)
            .WithDescription(Blank(request.Description))
            .UsingJobData(data)
            .StartAt(request.RunAt ?? DateTimeOffset.UtcNow)
            .WithSimpleSchedule(s => s.WithMisfireHandlingInstructionFireNow())
            .Build();

        // Quartz may start the job before it says that it was scheduled, so this comes first.
        ReportScheduled(trigger, request.Function, null);
        try
        {
            await scheduler.ScheduleJob(trigger, CancellationToken.None);
        }
        catch
        {
            ReportPlannedGone(trigger.Key, request.Function, JobStatus.Scheduled);
            throw;
        }
    }

    private async Task<Planned?> FindOneTimeAsync(string id, CancellationToken cancellationToken)
    {
        var planned = await FindAsync(Guid.TryParse(id, out _) ? new TriggerKey(id, QuartzMapping.OneTimeGroup) : QuartzMapping.ToTriggerKey(id), cancellationToken);

        return planned is not null && !QuartzMapping.IsRecurring(planned.Trigger) && IsWaiting(planned)
            ? planned
            : null;
    }

    private static JobSummary ToSummary(Planned p) => new(
        p.Id, p.Function, p.Description, JobStatus.Scheduled, p.Trigger.GetNextFireTimeUtc() ?? p.Trigger.StartTimeUtc,
        null, null, null, 0, 1, null, null, false, null);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

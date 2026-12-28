using System.Diagnostics.CodeAnalysis;
using CronExpressionDescriptor;
using Hangfire;
using Hangfire.Storage;
using JobPilot.Access;
using JobPilot.Jobs;
using JobPilot.Providers;
using Cron = JobPilot.Jobs.Cron;

namespace JobPilot.Hangfire;

internal sealed partial class HangfireJobProvider
{
    private const int RecentRunCount = 10;

    Task<PagedResult<RecurringJobSummary>> IRecurringJobs.QueryAsync(RecurringJobQuery query, CancellationToken cancellationToken)
    {
        var term = query.Search?.Trim();
        var matches = (query.IsEnabled == false ? new List<RecurringJobDto>() : GetRecurringJobs(query.AllowedFunctions))
            .Select(r => (Job: r, Function: FunctionNameOf(r)))
            .Where(r => query.Functions is not { Count: > 0 } functions || functions.Contains(r.Function))
            .Where(r => string.IsNullOrEmpty(term) || r.Function.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        r.Job.Id.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Function, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Job.Id, StringComparer.Ordinal)
            .Select(r => r.Job)
            .ToList();
        var page = matches.Skip((query.SafePage - 1) * query.SafePageSize).Take(query.SafePageSize).ToList();
        var runs = GetRuns(page.Select(FunctionNameOf).ToHashSet(StringComparer.Ordinal));
        return Task.FromResult(new PagedResult<RecurringJobSummary>(page.Select(r => ToSummary(r, runs[r.Id])).ToList(), matches.Count,
            query.SafePage, query.SafePageSize));
    }

    Task<RecurringJobDetail?> IRecurringJobs.GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(
        Find(id) is { } job
            ? new RecurringJobDetail(ToSummary(job, GetRuns(new HashSet<string> { FunctionNameOf(job) })[id]), HangfireArguments.Format(job.Job),
                Array.Empty<int>(), Utc(job.CreatedAt), null)
            : null);

    Task<string> IRecurringJobs.CreateAsync(RecurringJobRequest request, CancellationToken cancellationToken)
    {
        // Hangfire identifies a recurring job by a name of your choice; the description is the natural one.
        var id = string.IsNullOrWhiteSpace(request.Description) ? $"{request.Function}-{Guid.NewGuid().ToString("N")[..8]}" : request.Description.Trim();
        if (id.Length > 80 || id.IndexOfAny(new[] { '/', '\\', '?', '#', '%', '&', '+' }) >= 0)
        {
            throw new JobPilotValidationException("Hangfire uses the description as the job's ID. Keep it under 80 characters, without / \\ ? # % & or +.");
        }

        if (Find(id) is not null)
        {
            throw new JobPilotValidationException($"Hangfire already has a recurring job called '{id}'. Use another description.");
        }

        _recurring.AddOrUpdate(id, BuildJob(request.Function, request.ArgumentsJson), Cron.Normalize(request.Cron),
            new RecurringJobOptions { TimeZone = _options.ScheduleTimeZone });
        return Task.FromResult(id);
    }

    Task IRecurringJobs.UpdateAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken)
    {
        var existing = Find(id) ?? throw new NotFoundException("Recurring job not found.");
        if (!string.IsNullOrWhiteSpace(request.Description) && request.Description.Trim() != id)
        {
            throw new JobPilotValidationException("Hangfire uses the description as the job's ID, so it can't be changed. Create a new recurring job instead.");
        }

        var cron = Cron.Normalize(request.Cron);
        if (TryFromHangfire(existing.Cron, out var shown) && shown == cron)
        {
            cron = existing.Cron; // unchanged: keep it exactly as the host wrote it
        }

        _recurring.AddOrUpdate(id, BuildJob(request.Function, request.ArgumentsJson), cron, new RecurringJobOptions { TimeZone = ZoneOf(existing) });
        return Task.CompletedTask;
    }

    Task IRecurringJobs.SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken) =>
        throw new NotSupportedByProviderException("pausing recurring jobs");

    Task IRecurringJobs.TriggerAsync(string id, CancellationToken cancellationToken)
    {
        _ = Find(id) ?? throw new NotFoundException("Recurring job not found.");
        _recurring.TriggerJob(id);
        return Task.CompletedTask;
    }

    Task IRecurringJobs.DeleteAsync(string id, CancellationToken cancellationToken)
    {
        _recurring.RemoveIfExists(id);
        return Task.CompletedTask;
    }

    Task<PagedResult<RecurringRun>> IRecurringJobs.QueryRunsAsync(string id, RunQuery query, CancellationToken cancellationToken)
    {
        var job = Find(id) ?? throw new NotFoundException("Recurring job not found.");
        var runs = GetRuns(new HashSet<string> { FunctionNameOf(job) }, limitPerJob: int.MaxValue)[id]
            .Where(r => query.Status is null || r.Status == query.Status).ToList();
        var page = runs.Skip((query.SafePage - 1) * query.SafePageSize).Take(query.SafePageSize)
            .Select(r => Load(r.Id)?.Summary).OfType<JobSummary>()
            .Select(s => new RecurringRun(s.Id, id, s.Status, s.ScheduledFor ?? s.StartedAt ?? DateTimeOffset.UtcNow, s.StartedAt, s.Duration, s.Attempts,
                s.Error, null, s.Worker))
            .ToList();
        return Task.FromResult(new PagedResult<RecurringRun>(page, runs.Count, query.SafePage, query.SafePageSize));
    }

    Task<string?> IRecurringJobs.GetRunFunctionAsync(string runId, CancellationToken cancellationToken) =>
        Task.FromResult(Load(runId)?.Summary is { ParentId: not null } run ? run.Function : null);

    Task IRecurringJobs.DeleteRunAsync(string runId, CancellationToken cancellationToken) =>
        throw new JobPilotValidationException("Hangfire removes finished runs itself when they expire.");

    private List<RecurringJobDto> GetRecurringJobs(IReadOnlyCollection<string>? allowedFunctions)
    {
        using var connection = _storage.GetConnection();
        return connection.GetRecurringJobs().Where(r => !r.Removed && (allowedFunctions is null || allowedFunctions.Contains(FunctionNameOf(r)))).ToList();
    }

    private RecurringJobDto? Find(string id) => GetRecurringJobs(null).FirstOrDefault(r => r.Id == id);

    private static string FunctionNameOf(RecurringJobDto job) => job.Job is null ? "(unknown job)" : FunctionNameOf(job.Job);

    /// <summary>
    /// Runs per recurring job, newest first. Hangfire doesn't index them, so this looks through the newest jobs of these
    /// functions and asks each one which recurring job started it.
    /// </summary>
    private ILookup<string, Row> GetRuns(HashSet<string> functions, int limitPerJob = RecentRunCount)
    {
        using var connection = _storage.GetConnection();
        var found = new List<(string RecurringId, Row Row)>();
        foreach (var group in StartedStatuses.SelectMany(s => Read(s, functions)).DistinctBy(r => r.Id).GroupBy(r => r.Function))
        {
            // For lists, stop early: a busy function doesn't need its whole history read to show ten results.
            foreach (var row in group.OrderByDescending(r => r.At).Take(limitPerJob == int.MaxValue ? int.MaxValue : limitPerJob * 10))
            {
                if (RecurringIdOf(connection, row.Id) is { } recurringId)
                {
                    found.Add((recurringId, row));
                }
            }
        }

        return found.ToLookup(f => f.RecurringId, f => f.Row, StringComparer.Ordinal);
    }

    private RecurringJobSummary ToSummary(RecurringJobDto job, IEnumerable<Row> runs)
    {
        var finished = runs.Where(r => r.Status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled).Take(RecentRunCount).ToList();
        var zone = ZoneOf(job);
        var isCron = TryFromHangfire(job.Cron, out var cron);
        return new RecurringJobSummary(
            job.Id,
            FunctionNameOf(job),
            job.Id,
            cron ?? job.Cron,
            true,
            Utc(job.NextExecution),
            finished.Count > 0 ? finished[0].At : Utc(job.LastExecution),
            finished.Count > 0 ? finished[0].Status : job.LastJobState is { } state ? ToStatus(state) : null,
            finished.Select(r => r.Status).Reverse().ToList(),
            0,
            ScheduleDescription: isCron ? null : Describe(job.Cron),
            TimeZoneId: zone.Equals(_options.ScheduleTimeZone) ? null : zone.Id);
    }

    private static TimeZoneInfo ZoneOf(RecurringJobDto job) => PreferenceService.TryFindTimeZone(job.TimeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>
    /// Hangfire accepts 5 or 6 fields; JobPilot always shows seconds. False for what JobPilot's format doesn't have, such as L, W, # and @daily.
    /// </summary>
    internal static bool TryFromHangfire(string? expression, [NotNullWhen(true)] out string? cron)
    {
        cron = Cron.Normalize(expression ?? string.Empty);
        var fields = cron.Split(' ');
        if (fields.Length == 5)
        {
            cron = "0 " + cron;
        }

        cron = cron.Replace('?', '*');
        if (Cron.TryParse(cron, out _))
        {
            return true;
        }

        cron = null;
        return false;
    }

    private static string Describe(string expression)
    {
        try
        {
            return ExpressionDescriptor.GetDescription(expression, new CronExpressionDescriptor.Options { Use24HourTimeFormat = true, ThrowExceptionOnParseError = false });
        }
        catch (FormatException)
        {
            return expression;
        }
    }
}

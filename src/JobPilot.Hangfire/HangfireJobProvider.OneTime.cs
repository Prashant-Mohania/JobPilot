using Hangfire;
using Hangfire.States;
using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Hangfire;

internal sealed partial class HangfireJobProvider
{
    Task<PagedResult<JobSummary>> IOneTimeJobs.QueryAsync(JobQuery query, CancellationToken cancellationToken)
    {
        var term = query.Search?.Trim();
        var rows = (query.Status is { } status ? new[] { status } : AllStatuses)
            .SelectMany(s => Read(s, query.AllowedFunctions))
            .Where(r => query.Functions is not { Count: > 0 } functions || functions.Contains(r.Function))
            .Where(r => string.IsNullOrEmpty(term) || r.Id == term || r.Function.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Where(r => (query.From is null || r.At >= query.From) && (query.To is null || r.At < query.To))
            .DistinctBy(r => r.Id) // a job can change state between two reads
            .OrderByDescending(r => r.At)
            .ToList();
        var page = rows.Skip((query.SafePage - 1) * query.SafePageSize).Take(query.SafePageSize)
            .Select(r => Load(r.Id)?.Summary).OfType<JobSummary>().ToList();
        return Task.FromResult(new PagedResult<JobSummary>(page, rows.Count, query.SafePage, query.SafePageSize));
    }

    Task<JobDetail?> IOneTimeJobs.GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(Load(id));

    Task<string> IOneTimeJobs.CreateAsync(OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        var job = BuildJob(request.Function, request.ArgumentsJson);
        IState state = request.RunAt is { } at && at > DateTimeOffset.UtcNow ? new ScheduledState(at.UtcDateTime) : new EnqueuedState();
        var parameters = new Dictionary<string, object>();
        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            parameters[DescriptionParameter] = request.Description.Trim();
        }

        return Task.FromResult(_client.Create(job, state, parameters)
                               ?? throw new JobPilotException("Hangfire didn't create the job. A job filter may have cancelled it."));
    }

    Task IOneTimeJobs.UpdateAsync(string id, OneTimeJobRequest request, CancellationToken cancellationToken)
    {
        var existing = Load(id) ?? throw new NotFoundException("Job not found.");
        var sameArguments = HangfireArguments.Format(BuildJob(request.Function, request.ArgumentsJson)) == existing.ArgumentsJson;
        if (request.Function != existing.Summary.Function || !sameArguments ||
            (request.Description?.Trim() ?? string.Empty) != (existing.Summary.Description ?? string.Empty))
        {
            throw new JobPilotValidationException("Hangfire can only change when a job runs. To change anything else, delete it and create a new one.");
        }

        var changed = request.RunAt is { } at && at > DateTimeOffset.UtcNow
            ? _client.ChangeState(id, new ScheduledState(at.UtcDateTime), ScheduledState.StateName)
            : _client.ChangeState(id, new EnqueuedState(), ScheduledState.StateName);
        return changed ? Task.CompletedTask : throw new JobPilotValidationException("The job started before it could be changed.");
    }

    /// <summary>Hangfire's delete: the job never runs again, and stays listed as cancelled until Hangfire expires it.</summary>
    Task<int> IOneTimeJobs.DeleteAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken) =>
        Task.FromResult(ids.Distinct(StringComparer.Ordinal).Count(id => _client.ChangeState(id, new DeletedState { Reason = "Deleted in JobPilot" }, null)));

    /// <summary>Deleting a running job cancels its token, on whichever server runs it.</summary>
    Task<bool> IOneTimeJobs.CancelAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(_client.ChangeState(id, new DeletedState { Reason = "Stopped in JobPilot" }, ProcessingState.StateName));

    Task<string> IOneTimeJobs.RetryAsync(string id, CancellationToken cancellationToken)
    {
        var job = _storage.GetMonitoringApi().JobDetails(id)?.Job
                  ?? throw new JobPilotValidationException("Hangfire can't load this job any more, so it can't run again. Its class or method may have been removed.");
        var parameters = new Dictionary<string, object>();
        if (Load(id)?.Summary.Description is { } description)
        {
            parameters[DescriptionParameter] = description;
        }

        return Task.FromResult(_client.Create(job, new EnqueuedState(), parameters)
                               ?? throw new JobPilotException("Hangfire didn't create the job. A job filter may have cancelled it."));
    }
}

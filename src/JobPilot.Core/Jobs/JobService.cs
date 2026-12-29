using JobPilot.Access;
using JobPilot.Live;
using JobPilot.Providers;
using Microsoft.Extensions.Logging;

namespace JobPilot.Jobs;

/// <summary>A job group as shown next to a function.</summary>
public sealed record GroupLabel(string Id, string Name, string Color);

/// <summary>What the dashboard may show for the current caller: capabilities intersected with permissions.</summary>
public sealed record CallerContext(JobPilotAccess Access, ProviderDescriptor Provider, IReadOnlyList<FunctionInfo> VisibleFunctions)
{
    public bool Supports(ProviderCapabilities capability) => (Provider.Capabilities & capability) == capability;
}

/// <summary>
/// The only way the dashboard and the REST API reach a scheduler. Every read is filtered to what the caller
/// may see; every action is checked against the caller's role and job groups before the provider is called.
/// </summary>
public sealed class JobService
{
    private readonly IJobProviderRegistry _registry;
    private readonly IAccessResolver _resolver;
    private readonly IJobPilotPrincipalAccessor _principal;
    private readonly JobPilotAuthorizer _authorizer;
    private readonly IJobGroupStore _groups;
    private readonly JobChangeMonitor _changes;
    private readonly ILogger<JobService> _logger;

    public JobService(IJobProviderRegistry registry, IAccessResolver resolver, IJobPilotPrincipalAccessor principal,
        JobPilotAuthorizer authorizer, IJobGroupStore groups, JobChangeMonitor changes, ILogger<JobService> logger)
    {
        _registry = registry;
        _resolver = resolver;
        _principal = principal;
        _authorizer = authorizer;
        _groups = groups;
        _changes = changes;
        _logger = logger;
    }

    /// <summary>The job groups each function belongs to (only groups the caller can see).</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<GroupLabel>>> GetGroupLabelsAsync(IEnumerable<string> functions,
        CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var wanted = functions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, IReadOnlyList<GroupLabel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in await _groups.ListAsync(cancellationToken))
        {
            if (!access.SeesAllGroups && !access.GroupIds.Contains(group.Id))
            {
                continue;
            }

            foreach (var function in group.AllFunctions.Where(wanted.Contains))
            {
                var list = result.TryGetValue(function, out var existing) ? existing.ToList() : new List<GroupLabel>();
                list.Add(new GroupLabel(group.Id, group.Name, group.Color));
                result[function] = list;
            }
        }

        return result;
    }

    public IReadOnlyList<ProviderDescriptor> Providers => _registry.Providers.Select(p => p.Descriptor).ToList();

    public async Task<JobPilotAccess> GetAccessAsync(CancellationToken cancellationToken = default) =>
        await _resolver.ResolveAsync(await _principal.GetPrincipalAsync(), cancellationToken)
        ?? throw new ForbiddenException("You don't have access to JobPilot.");

    public async Task<CallerContext> GetContextAsync(string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var p = _registry.Get(provider);
        var functions = await GetAllFunctionsAsync(p, cancellationToken);
        var visible = new List<FunctionInfo>();
        foreach (var f in functions)
        {
            if (await _authorizer.CanAsync(access, Permission.View, f.Name, cancellationToken))
            {
                visible.Add(f);
            }
        }

        return new CallerContext(access, p.Descriptor, visible);
    }

    public async Task<Permission> GetPermissionsAsync(string function, CancellationToken cancellationToken = default) =>
        await _authorizer.GetPermissionsAsync(await GetAccessAsync(cancellationToken), function, cancellationToken);

    /// <summary>Permissions for many functions at once, for rendering action buttons.</summary>
    public async Task<IReadOnlyDictionary<string, Permission>> GetPermissionsAsync(IEnumerable<string> functions, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var result = new Dictionary<string, Permission>(StringComparer.Ordinal);
        foreach (var f in functions.Distinct(StringComparer.Ordinal))
        {
            result[f] = await _authorizer.GetPermissionsAsync(access, f, cancellationToken);
        }

        return result;
    }

    // ---- Functions & statistics -----------------------------------------------------------

    public async Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(string? provider = null, Permission permission = Permission.View,
        CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var p = _registry.Get(provider);
        var result = new List<FunctionInfo>();
        foreach (var f in await GetAllFunctionsAsync(p, cancellationToken))
        {
            if (await _authorizer.CanAsync(access, permission, f.Name, cancellationToken))
            {
                result.Add(f);
            }
        }

        return result;
    }

    public async Task<StatsSummary> GetSummaryAsync(TimeRange range, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").GetSummaryAsync(range, allowed, cancellationToken);
    }

    /// <summary>Failed jobs and runs in the range, without the rest of the summary.</summary>
    public async Task<int> CountFailedAsync(TimeRange range, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").CountFailedAsync(range, allowed, cancellationToken);
    }

    public async Task<IReadOnlyList<TimelineBucket>> GetDailyTimelineAsync(int days, TimeZoneInfo zone, string? provider = null,
        CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").GetDailyTimelineAsync(Math.Clamp(days, 1, 90), zone, allowed, cancellationToken);
    }

    public async Task<IReadOnlyList<UpcomingRun>> GetUpcomingAsync(int count, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").GetUpcomingAsync(Math.Clamp(count, 1, 100), allowed, cancellationToken);
    }

    public async Task<IReadOnlyList<JobSummary>> GetRunningAsync(string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").GetRunningAsync(allowed, cancellationToken);
    }

    public async Task<IReadOnlyList<JobSummary>> GetRecentFailuresAsync(int count, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IJobStatistics>(p, "statistics").GetRecentFailuresAsync(Math.Clamp(count, 1, 100), allowed, cancellationToken);
    }

    // ---- One-time jobs ------------------------------------------------------------------------

    public async Task<PagedResult<JobSummary>> QueryJobsAsync(JobQuery query, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IOneTimeJobs>(p, "one-time jobs").QueryAsync(query with { AllowedFunctions = allowed }, cancellationToken);
    }

    public async Task<JobDetail> GetJobAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var job = await Feature<IOneTimeJobs>(_registry.Get(provider), "one-time jobs").GetAsync(id, cancellationToken);
        if (job is null || !await _authorizer.CanAsync(access, Permission.View, job.Summary.Function, cancellationToken))
        {
            throw new NotFoundException("Job not found.");
        }

        return job;
    }

    public async Task<string> CreateJobAsync(OneTimeJobRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        ValidateArguments(request.ArgumentsJson);
        ValidateRetries(_registry.Get(provider), request.Retries, request.RetryIntervalsSeconds);
        await _authorizer.DemandAsync(access, Permission.Edit, request.Function, cancellationToken);
        var id = await Feature<IOneTimeJobs>(_registry.Get(provider), "one-time jobs").CreateAsync(request, cancellationToken);
        AnnounceJob(provider, id);
        Audit(access, "created job {Id} ({Function})", id, request.Function);
        return id;
    }

    public async Task UpdateJobAsync(string id, OneTimeJobRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        ValidateArguments(request.ArgumentsJson);
        ValidateRetries(_registry.Get(provider), request.Retries, request.RetryIntervalsSeconds);
        var jobs = Feature<IOneTimeJobs>(_registry.Get(provider), "one-time jobs");
        var existing = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Job not found.");
        await _authorizer.DemandAsync(access, Permission.Edit, existing.Summary.Function, cancellationToken);
        await _authorizer.DemandAsync(access, Permission.Edit, request.Function, cancellationToken);
        if (existing.Summary.Status is not (JobStatus.Scheduled or JobStatus.Queued))
        {
            throw new JobPilotValidationException("Only jobs that haven't started can be edited. Use Retry to run it again.");
        }

        await jobs.UpdateAsync(id, request, cancellationToken);
        AnnounceJob(provider, id, existing.Summary);
        Audit(access, "updated job {Id} ({Function})", id, request.Function);
    }

    public async Task<int> DeleteJobsAsync(IReadOnlyCollection<string> ids, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var jobs = Feature<IOneTimeJobs>(_registry.Get(provider), "one-time jobs");
        var existing = new List<JobSummary>();
        foreach (var id in ids)
        {
            var job = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException($"Job {id} not found.");
            await _authorizer.DemandAsync(access, Permission.Delete, job.Summary.Function, cancellationToken);
            existing.Add(job.Summary);
        }

        var deleted = await jobs.DeleteAsync(ids, cancellationToken);
        existing.ForEach(job => AnnounceJob(provider, job.Id, job));
        Audit(access, "deleted {Count} job(s): {Ids}", deleted, string.Join(", ", ids));
        return deleted;
    }

    public async Task<bool> CancelJobAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var p = _registry.Get(provider);
        RequireCapability(p, ProviderCapabilities.CancelRunning, "cancelling running jobs");
        var jobs = Feature<IOneTimeJobs>(p, "one-time jobs");
        var job = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Job not found.");
        await _authorizer.DemandAsync(access, Permission.Cancel, job.Summary.Function, cancellationToken);
        var cancelled = await jobs.CancelAsync(id, cancellationToken);
        AnnounceJob(provider, id, job.Summary);
        Audit(access, "cancelled job {Id} ({Function}): {Result}", id, job.Summary.Function, cancelled);
        return cancelled;
    }

    public async Task<string> RetryJobAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var jobs = Feature<IOneTimeJobs>(_registry.Get(provider), "one-time jobs");
        var job = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Job not found.");
        await _authorizer.DemandAsync(access, Permission.Run, job.Summary.Function, cancellationToken);
        var newId = await jobs.RetryAsync(id, cancellationToken);
        AnnounceJob(provider, newId);
        Audit(access, "retried job {Id} as {NewId} ({Function})", id, newId, job.Summary.Function);
        return newId;
    }

    // ---- Recurring jobs -----------------------------------------------------------------------

    public async Task<PagedResult<RecurringJobSummary>> QueryRecurringAsync(RecurringJobQuery query, string? provider = null,
        CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IRecurringJobs>(p, "recurring jobs").QueryAsync(query with { AllowedFunctions = allowed }, cancellationToken);
    }

    public async Task<RecurringJobDetail> GetRecurringAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var job = await Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs").GetAsync(id, cancellationToken);
        if (job is null || !await _authorizer.CanAsync(access, Permission.View, job.Summary.Function, cancellationToken))
        {
            throw new NotFoundException("Recurring job not found.");
        }

        return job;
    }

    public async Task<string> CreateRecurringAsync(RecurringJobRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        Cron.Validate(request.Cron);
        ValidateArguments(request.ArgumentsJson);
        ValidateRetries(_registry.Get(provider), request.Retries, request.RetryIntervalsSeconds);
        await _authorizer.DemandAsync(access, Permission.Edit, request.Function, cancellationToken);
        if (!request.IsEnabled)
        {
            RequireCapability(_registry.Get(provider), ProviderCapabilities.PauseRecurring, "pausing recurring jobs");
        }

        var id = await Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs").CreateAsync(request, cancellationToken);
        AnnounceRecurring(provider, id, isNew: true);
        Audit(access, "created recurring job {Id} ({Function}, {Cron})", id, request.Function, request.Cron);
        return id;
    }

    public async Task UpdateRecurringAsync(string id, RecurringJobRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        Cron.Validate(request.Cron);
        ValidateArguments(request.ArgumentsJson);
        ValidateRetries(_registry.Get(provider), request.Retries, request.RetryIntervalsSeconds);
        var jobs = Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs");
        var existing = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        await _authorizer.DemandAsync(access, Permission.Edit, existing.Summary.Function, cancellationToken);
        await _authorizer.DemandAsync(access, Permission.Edit, request.Function, cancellationToken);
        if (existing.Summary.IsEnabled != request.IsEnabled)
        {
            RequireCapability(_registry.Get(provider), ProviderCapabilities.PauseRecurring, "pausing recurring jobs");
            await _authorizer.DemandAsync(access, Permission.Pause, request.Function, cancellationToken);
        }

        await jobs.UpdateAsync(id, request, cancellationToken);
        AnnounceRecurring(provider, id);
        Audit(access, "updated recurring job {Id} ({Function}, {Cron})", id, request.Function, request.Cron);
    }

    public async Task SetRecurringEnabledAsync(string id, bool enabled, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var p = _registry.Get(provider);
        RequireCapability(p, ProviderCapabilities.PauseRecurring, "pausing recurring jobs");
        var jobs = Feature<IRecurringJobs>(p, "recurring jobs");
        var existing = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        await _authorizer.DemandAsync(access, Permission.Pause, existing.Summary.Function, cancellationToken);
        await jobs.SetEnabledAsync(id, enabled, cancellationToken);
        AnnounceRecurring(provider, id);
        Audit(access, "{Action} recurring job {Id} ({Function})", enabled ? "resumed" : "paused", id, existing.Summary.Function);
    }

    public async Task TriggerRecurringAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var jobs = Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs");
        var existing = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        await _authorizer.DemandAsync(access, Permission.Run, existing.Summary.Function, cancellationToken);
        await jobs.TriggerAsync(id, cancellationToken);
        AnnounceRecurring(provider, id);
        Audit(access, "ran recurring job {Id} ({Function}) now", id, existing.Summary.Function);
    }

    public async Task DeleteRecurringAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var jobs = Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs");
        var existing = await jobs.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Recurring job not found.");
        await _authorizer.DemandAsync(access, Permission.Delete, existing.Summary.Function, cancellationToken);
        await jobs.DeleteAsync(id, cancellationToken);
        AnnounceRecurring(provider, id);
        Audit(access, "deleted recurring job {Id} ({Function})", id, existing.Summary.Function);
    }

    public async Task<PagedResult<RecurringRun>> QueryRecurringRunsAsync(string id, RunQuery query, string? provider = null,
        CancellationToken cancellationToken = default)
    {
        await GetRecurringAsync(id, provider, cancellationToken); // visibility check
        return await Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs").QueryRunsAsync(id, query, cancellationToken);
    }

    public async Task DeleteRecurringRunAsync(string runId, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var jobs = Feature<IRecurringJobs>(_registry.Get(provider), "recurring jobs");
        var function = await jobs.GetRunFunctionAsync(runId, cancellationToken) ?? throw new NotFoundException("Run not found.");
        await _authorizer.DemandAsync(access, Permission.Delete, function, cancellationToken);
        await jobs.DeleteRunAsync(runId, cancellationToken);
        Publish(_registry.Get(provider), new JobChange { Job = JobChange.RemovedJob(runId) with { Function = function }, Removed = true });
        Audit(access, "deleted run record {Id} ({Function})", runId, function);
    }

    // ---- Chains -------------------------------------------------------------------------------

    public async Task<PagedResult<ChainSummary>> QueryChainsAsync(ChainQuery query, string? provider = null, CancellationToken cancellationToken = default)
    {
        var (p, allowed) = await ScopeAsync(provider, cancellationToken);
        return await Feature<IChainJobs>(p, "chains").QueryAsync(query with { AllowedFunctions = allowed }, cancellationToken);
    }

    public async Task<ChainDetail> GetChainAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var chain = await Feature<IChainJobs>(_registry.Get(provider), "chains").GetAsync(id, cancellationToken);
        if (chain is null || !await CanAllAsync(access, Permission.View, chain.Steps.Select(s => s.Function), cancellationToken))
        {
            throw new NotFoundException("Chain not found.");
        }

        return chain;
    }

    public async Task<string> CreateChainAsync(ChainRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        ValidateChain(request);
        await DemandAllAsync(access, Permission.Edit, ChainFunctions(request), cancellationToken);
        var id = await Feature<IChainJobs>(_registry.Get(provider), "chains").CreateAsync(request, cancellationToken);
        AnnounceChain(provider, id);
        Audit(access, "created chain {Id} ({Name})", id, request.Name);
        return id;
    }

    public async Task UpdateChainAsync(string id, ChainRequest request, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        ValidateChain(request);
        var chains = Feature<IChainJobs>(_registry.Get(provider), "chains");
        var existing = await chains.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Chain not found.");
        await DemandAllAsync(access, Permission.Edit, existing.Steps.Select(s => s.Function), cancellationToken);
        await DemandAllAsync(access, Permission.Edit, ChainFunctions(request), cancellationToken);
        await chains.UpdateAsync(id, request, cancellationToken);
        AnnounceChain(provider, id, existing);
        Audit(access, "updated chain {Id} ({Name})", id, request.Name);
    }

    public async Task<string> TriggerChainAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var chains = Feature<IChainJobs>(_registry.Get(provider), "chains");
        var existing = await chains.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Chain not found.");
        await DemandAllAsync(access, Permission.Run, existing.Steps.Select(s => s.Function), cancellationToken);
        var newId = await chains.TriggerAsync(id, cancellationToken);
        AnnounceChain(provider, newId);
        Audit(access, "ran chain {Id} as {NewId}", id, newId);
        return newId;
    }

    public async Task DeleteChainAsync(string id, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        var chains = Feature<IChainJobs>(_registry.Get(provider), "chains");
        var existing = await chains.GetAsync(id, cancellationToken) ?? throw new NotFoundException("Chain not found.");
        await DemandAllAsync(access, Permission.Delete, existing.Steps.Select(s => s.Function), cancellationToken);
        await chains.DeleteAsync(id, cancellationToken);
        AnnounceChain(provider, id, existing);
        Audit(access, "deleted chain {Id} ({Name})", id, existing.Summary.Name);
    }

    // ---- Host ---------------------------------------------------------------------------------

    public async Task<HostStatus> GetHostStatusAsync(string? provider = null, CancellationToken cancellationToken = default)
    {
        await GetAccessAsync(cancellationToken);
        return await Feature<IHostController>(_registry.Get(provider), "host control").GetStatusAsync(cancellationToken);
    }

    public async Task ControlHostAsync(HostAction action, string? provider = null, CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(cancellationToken);
        if (!access.CanControlHost)
        {
            throw new ForbiddenException("Your role can't start or stop the scheduler host.");
        }

        await Feature<IHostController>(_registry.Get(provider), "host control").ControlAsync(action, cancellationToken);
        Announce(provider, async p => new JobChange { Host = await p.GetFeature<IHostController>()!.GetStatusAsync(CancellationToken.None) });
        Audit(access, "{Action} the scheduler host", action);
    }

    // ---- Helpers ------------------------------------------------------------------------------

    /// <summary>
    /// Shows a change made here on open dashboards, whatever the scheduler reports itself. Reading the new state must not
    /// delay or fail the action, so it happens afterwards. Pages skip the result if they already know something newer.
    /// </summary>
    private void Announce(string? provider, Func<IJobProvider, Task<JobChange?>> read)
    {
        var p = _registry.Get(provider);
        _ = Task.Run(async () =>
        {
            try
            {
                var at = DateTimeOffset.UtcNow;
                if (await read(p) is { } change)
                {
                    Publish(p, change with { At = at });
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Showing a change on open dashboards failed. They show it after a reload.");
            }
        });
    }

    private void Publish(IJobProvider provider, JobChange change) => _changes.Publish(change with { Provider = provider.Descriptor.Key });

    /// <param name="before">The job before the change, or null for a new one.</param>
    private void AnnounceJob(string? provider, string id, JobSummary? before = null) => Announce(provider, async p =>
    {
        // Deleting doesn't always remove a job: Hangfire keeps it as cancelled.
        var now = (await p.GetFeature<IOneTimeJobs>()!.GetAsync(id, CancellationToken.None))?.Summary;
        return (now ?? before) is { } job
            ? new JobChange
            {
                Job = job, Removed = now is null, IsNew = before is null, PreviousStatus = before?.Status,
                InJobList = job.ParentId is null || job.RecurringId is not null
            }
            : null;
    });

    private void AnnounceRecurring(string? provider, string id, bool isNew = false) => Announce(provider, async p =>
        await p.GetFeature<IRecurringJobs>()!.GetAsync(id, CancellationToken.None) is { } job
            ? new JobChange { Recurring = job.Summary, IsNew = isNew }
            : new JobChange { Recurring = JobChange.RemovedRecurring(id), Removed = true });

    private void AnnounceChain(string? provider, string id, ChainDetail? before = null)
    {
        Announce(provider, async p =>
        {
            var now = await p.GetFeature<IChainJobs>()!.GetAsync(id, CancellationToken.None);
            return (now ?? before) is { } chain
                ? new JobChange
                {
                    Chain = chain with { Steps = chain.Steps.Select(s => s with { ArgumentsJson = null }).ToList() },
                    Removed = now is null,
                    IsNew = before is null
                }
                : null;
        });

        // The first step is also listed as a job.
        if (_registry.Get(provider).GetFeature<IOneTimeJobs>() is not null)
        {
            var root = before?.Steps.FirstOrDefault(s => s.Id == id);
            AnnounceJob(provider, id, root is null ? null
                : JobChange.RemovedJob(id) with { Function = root.Function, Status = root.Status ?? JobStatus.Scheduled });
        }
    }

    /// <summary>
    /// Which functions the caller may see, for pages that show changes as they happen. Null means all of them. It holds
    /// until <see cref="IAccessResolver.Invalidated"/> says otherwise.
    /// </summary>
    public async Task<IReadOnlyCollection<string>?> GetVisibleFunctionsAsync(string? provider = null, CancellationToken cancellationToken = default) =>
        (await ScopeAsync(provider, cancellationToken)).Allowed;

    private async Task<(IJobProvider Provider, IReadOnlyCollection<string>? Allowed)> ScopeAsync(string? provider, CancellationToken cancellationToken)
    {
        var access = await GetAccessAsync(cancellationToken);
        var p = _registry.Get(provider);
        var functions = (await GetAllFunctionsAsync(p, cancellationToken)).Select(f => f.Name);
        var allowed = await _authorizer.GetAllowedFunctionsAsync(access, functions, Permission.View, cancellationToken);
        return (p, allowed);
    }

    private static async Task<IReadOnlyList<FunctionInfo>> GetAllFunctionsAsync(IJobProvider provider, CancellationToken cancellationToken)
    {
        var catalog = provider.GetFeature<IFunctionCatalog>();
        return catalog is null ? Array.Empty<FunctionInfo>() : await catalog.GetFunctionsAsync(cancellationToken);
    }

    private static T Feature<T>(IJobProvider provider, string name) where T : class =>
        provider.GetFeature<T>() ?? throw new NotSupportedByProviderException(name);

    private static void RequireCapability(IJobProvider provider, ProviderCapabilities capability, string name)
    {
        if (!Has(provider, capability))
        {
            throw new NotSupportedByProviderException(name);
        }
    }

    private static bool Has(IJobProvider provider, ProviderCapabilities capability) =>
        (provider.Descriptor.Capabilities & capability) == capability;

    private async Task<bool> CanAllAsync(JobPilotAccess access, Permission permission, IEnumerable<string> functions, CancellationToken cancellationToken)
    {
        foreach (var f in functions.Distinct(StringComparer.Ordinal))
        {
            if (!await _authorizer.CanAsync(access, permission, f, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private async Task DemandAllAsync(JobPilotAccess access, Permission permission, IEnumerable<string> functions, CancellationToken cancellationToken)
    {
        foreach (var f in functions.Distinct(StringComparer.Ordinal))
        {
            await _authorizer.DemandAsync(access, permission, f, cancellationToken);
        }
    }

    private static IEnumerable<string> ChainFunctions(ChainRequest request) =>
        request.Steps.Select(s => s.Function).Prepend(request.RootFunction);

    private static void ValidateChain(ChainRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new JobPilotValidationException("Give the chain a name.");
        }

        if (string.IsNullOrWhiteSpace(request.RootFunction))
        {
            throw new JobPilotValidationException("Pick the function for the first step.");
        }

        ValidateArguments(request.RootArgumentsJson);
        foreach (var step in request.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Function))
            {
                throw new JobPilotValidationException("Every step needs a function.");
            }

            ValidateArguments(step.ArgumentsJson);
        }
    }

    public static void ValidateArguments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            using var _ = System.Text.Json.JsonDocument.Parse(json);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new JobPilotValidationException($"Arguments aren't valid JSON: {ex.Message}", ex);
        }
    }

    private static void ValidateRetries(IJobProvider provider, int retries, IReadOnlyList<int>? intervals)
    {
        if ((retries != 0 || intervals is { Count: > 0 }) && !Has(provider, ProviderCapabilities.RetryIntervals))
        {
            throw new JobPilotValidationException($"{provider.Descriptor.DisplayName} doesn't support retries per job. Set them in code instead.");
        }

        if (retries is < 0 or > 20)
        {
            throw new JobPilotValidationException("Retries must be between 0 and 20.");
        }

        if (intervals is not null && intervals.Any(i => i < 0))
        {
            throw new JobPilotValidationException("Retry waits can't be negative.");
        }
    }

    private void Audit(JobPilotAccess access, string message, params object?[] args)
    {
        var prefix = access.Kind == AccessKind.User ? "User {Actor} " : "API key {Actor} ";
        _logger.LogInformation(prefix + message, args.Prepend(access.DisplayName).ToArray());
    }
}

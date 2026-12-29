using System.Reflection;
using JobPilot.Jobs;
using JobPilot.Providers;
using Quartz;
using Quartz.Impl.Matchers;

namespace JobPilot.Quartz;

/// <summary>
/// JobPilot provider for Quartz.NET 3. What's planned comes from the scheduler; what ran comes from JobPilot's run history,
/// written by <see cref="QuartzRunRecorder"/>. A recurring job is a trigger that repeats; a one-time job is one that fires once.
/// </summary>
internal sealed partial class QuartzJobProvider : IJobProvider, IFunctionCatalog, IOneTimeJobs, IRecurringJobs, IJobStatistics, IHostController,
    IJobChangeFeed
{
    public const string Key = "quartz";

    private readonly ISchedulerFactory _factory;
    private readonly IRunHistoryStore _history;
    private readonly QuartzProviderOptions _options;
    private readonly PastDayCache _pastDays;
    private readonly Lazy<Dictionary<string, DeclaredJobFunction>> _declared = new(() =>
        JobFunctionCatalog.ByName(JobFunctionCatalog.Scan().Where(f => f.Method is null && !f.Type.IsAbstract && typeof(IJob).IsAssignableFrom(f.Type))));

    public QuartzJobProvider(ISchedulerFactory factory, IRunHistoryStore history, QuartzProviderOptions options, PastDayCache pastDays)
    {
        _factory = factory;
        _history = history;
        _options = options;
        _pastDays = pastDays;
        var version = typeof(IScheduler).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        Descriptor = new ProviderDescriptor(
            Key,
            "Quartz.NET",
            version.Split('+')[0],
            ProviderCapabilities.OneTimeJobs | ProviderCapabilities.RecurringJobs | ProviderCapabilities.PauseRecurring |
            ProviderCapabilities.CancelRunning | ProviderCapabilities.HostControl | ProviderCapabilities.Statistics,
            options.ScheduleTimeZone);
    }

    public ProviderDescriptor Descriptor { get; }

    public event Action<JobChangeKinds>? Changed;

    public void ReportChange(JobChangeKinds kinds) => Changed?.Invoke(kinds);

    public TFeature? GetFeature<TFeature>() where TFeature : class => this as TFeature;

    public async Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var scheduler = await GetSchedulerAsync(cancellationToken);
            await scheduler.GetTriggerGroupNames(cancellationToken);
            return new ProviderHealth(true, IsRunning(scheduler) ? "Running" : "Scheduler stopped");
        }
        catch (Exception ex)
        {
            return new ProviderHealth(false, ex.Message);
        }
    }

    public async Task<IScheduler> GetSchedulerAsync(CancellationToken cancellationToken)
    {
        if (_options.SchedulerName is not { } name)
        {
            return await _factory.GetScheduler(cancellationToken);
        }

        return await _factory.GetScheduler(name, cancellationToken)
               ?? throw new InvalidOperationException($"Quartz.NET has no scheduler named '{name}'. Check QuartzProviderOptions.SchedulerName.");
    }

    /// <summary>The instance id in a cluster. Outside one, every node has the same id, so the machine name says more.</summary>
    public async Task<string> GetWorkerNameAsync(CancellationToken cancellationToken)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var metadata = await scheduler.GetMetaData(cancellationToken);
        return metadata.JobStoreClustered ? scheduler.SchedulerInstanceId : Environment.MachineName;
    }

    // ---- Functions -----------------------------------------------------------------------------

    /// <summary>
    /// The <see cref="JobFunctionAttribute"/> name, or the full type name. Never the short type name: two jobs with the
    /// same class name in different namespaces must not share permissions.
    /// </summary>
    public string FunctionNameOf(IJobDetail job) => FunctionNameOf(job.JobType);

    private static string FunctionNameOf(Type type) =>
        type.GetCustomAttribute<JobFunctionAttribute>(inherit: false)?.Name ?? type.FullName ?? type.Name;

    public async Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(CancellationToken cancellationToken = default) =>
        (await GetJobTypesAsync(cancellationToken))
        .Select(pair => new FunctionInfo(pair.Key, JobPriority.Normal, 0, null, null, _declared.Value.GetValueOrDefault(pair.Key)?.ExampleArguments))
        .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Job classes marked with [JobFunction], plus every class the host already added to the scheduler.</summary>
    private async Task<Dictionary<string, Type>> GetJobTypesAsync(CancellationToken cancellationToken)
    {
        var result = _declared.Value.ToDictionary(p => p.Key, p => p.Value.Type, StringComparer.Ordinal);
        var scheduler = await GetSchedulerAsync(cancellationToken);
        foreach (var key in await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), cancellationToken))
        {
            if (await scheduler.GetJobDetail(key, cancellationToken) is { } job)
            {
                result.TryAdd(FunctionNameOf(job), job.JobType);
            }
        }

        return result;
    }

    /// <summary>One durable Quartz job per function, shared by everything JobPilot schedules for it.</summary>
    private async Task<JobKey> EnsureJobAsync(IScheduler scheduler, string function, CancellationToken cancellationToken)
    {
        if (!(await GetJobTypesAsync(cancellationToken)).TryGetValue(function, out var type))
        {
            throw new JobPilotValidationException($"Quartz.NET has no job named '{function}'.");
        }

        var key = new JobKey(function, QuartzMapping.JobGroupName);
        await scheduler.AddJob(JobBuilder.Create(type).WithIdentity(key).StoreDurably().Build(), replace: true, CancellationToken.None);
        return key;
    }

    // ---- Triggers ------------------------------------------------------------------------------

    private sealed record Planned(ITrigger Trigger, IJobDetail Job, string Function, TriggerState State)
    {
        public string Id => Trigger.Key.Group == QuartzMapping.OneTimeGroup ? Trigger.Key.Name : QuartzMapping.ToId(Trigger.Key);

        public string? Description => string.IsNullOrWhiteSpace(Trigger.Description) ? Job.Description : Trigger.Description;

        public bool IsEnabled => State != TriggerState.Paused;

        public string? ArgumentsJson
        {
            get
            {
                var data = new JobDataMap((IDictionary<string, object>)Job.JobDataMap);
                foreach (var (key, value) in Trigger.JobDataMap)
                {
                    data[key] = value;
                }

                return QuartzMapping.ToArgumentsJson(data);
            }
        }
    }

    private async Task<Planned?> FindAsync(TriggerKey? key, CancellationToken cancellationToken)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        if (key is null || await scheduler.GetTrigger(key, cancellationToken) is not { } trigger ||
            await scheduler.GetJobDetail(trigger.JobKey, cancellationToken) is not { } job)
        {
            return null;
        }

        return new Planned(trigger, job, FunctionNameOf(job), await scheduler.GetTriggerState(key, cancellationToken));
    }

    private async Task<List<Planned>> GetPlannedAsync(bool recurring, IReadOnlyCollection<string>? allowedFunctions, CancellationToken cancellationToken)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var result = new List<Planned>();
        foreach (var key in await scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup(), cancellationToken))
        {
            if (key.Group != QuartzMapping.RunNowGroup && await FindAsync(key, cancellationToken) is { } planned &&
                QuartzMapping.IsRecurring(planned.Trigger) == recurring && (recurring ? !IsOver(planned) : IsWaiting(planned)) &&
                (allowedFunctions is null || allowedFunctions.Contains(planned.Function)))
            {
                result.Add(planned);
            }
        }

        return result;
    }

    private static bool IsOver(Planned planned) => planned.State is TriggerState.None or TriggerState.Complete;

    /// <summary>Quartz can keep a one-time job's trigger until the job finishes. With no fire time left it has started, so the history covers it.</summary>
    private static bool IsWaiting(Planned planned) => !IsOver(planned) && planned.Trigger.GetNextFireTimeUtc() is not null;

    private static bool Matches(Planned planned, QueryBase query)
    {
        if (query.Functions is { Count: > 0 } functions && !functions.Contains(planned.Function))
        {
            return false;
        }

        var term = query.Search?.Trim();
        return string.IsNullOrEmpty(term) || planned.Id == term ||
               planned.Function.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               planned.Trigger.Key.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               (planned.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    // ---- Host ----------------------------------------------------------------------------------

    private static bool IsRunning(IScheduler scheduler) => scheduler is { IsStarted: true, InStandbyMode: false, IsShutdown: false };

    public async Task<HostStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        var metadata = await scheduler.GetMetaData(cancellationToken);
        var busy = await scheduler.GetCurrentlyExecutingJobs(cancellationToken);
        return new HostStatus(IsRunning(scheduler) ? HostState.Running : HostState.Stopped, await GetWorkerNameAsync(cancellationToken),
            metadata.ThreadPoolSize, busy.Count, null);
    }

    public async Task ControlAsync(HostAction action, CancellationToken cancellationToken = default)
    {
        var scheduler = await GetSchedulerAsync(cancellationToken);
        if (action is HostAction.Stop or HostAction.Restart)
        {
            await scheduler.Standby(CancellationToken.None); // Shutdown can't be undone; standby can
        }

        if (action is HostAction.Start or HostAction.Restart)
        {
            await scheduler.Start(CancellationToken.None);
        }
    }
}

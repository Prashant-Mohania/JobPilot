using System.Reflection;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Hangfire;

/// <summary>
/// JobPilot provider for Hangfire 1.8, on its monitoring API. Hangfire can't pause a schedule or filter jobs in its storage,
/// so pausing isn't offered, and lists look at the newest <see cref="HangfireProviderOptions.MaxJobsPerState"/> jobs per state.
/// </summary>
internal sealed partial class HangfireJobProvider : IJobProvider, IFunctionCatalog, IOneTimeJobs, IRecurringJobs, IJobStatistics,
    IJobChangeFeed
{
    private const string RecurringJobIdParameter = "RecurringJobId";
    private const string DescriptionParameter = "JobPilotDescription";

    private readonly JobStorage _storage;
    private readonly IBackgroundJobClientV2 _client;
    private readonly IRecurringJobManagerV2 _recurring;
    private readonly HangfireProviderOptions _options;
    private readonly IMemoryCache _cache;
    private readonly Lazy<Dictionary<string, DeclaredJobFunction>> _declared = new(() =>
        JobFunctionCatalog.ByName(JobFunctionCatalog.Scan().Where(f => f.Method is { IsPublic: true, ContainsGenericParameters: false })));

    public HangfireJobProvider(IServiceProvider services, HangfireProviderOptions options, IMemoryCache cache)
    {
        _storage = services.GetService<JobStorage>()
                   ?? throw new InvalidOperationException("Hangfire is not registered. Call services.AddHangfire(...) before AddHangfireProvider().");
        _client = services.GetService<IBackgroundJobClientV2>() ?? new BackgroundJobClient(_storage);
        _recurring = services.GetService<IRecurringJobManagerV2>() ?? new RecurringJobManager(_storage);
        _options = options;
        _cache = cache;
        var version = typeof(JobStorage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        Descriptor = new ProviderDescriptor(
            "hangfire",
            "Hangfire",
            version.Split('+')[0],
            ProviderCapabilities.OneTimeJobs | ProviderCapabilities.RecurringJobs | ProviderCapabilities.CancelRunning | ProviderCapabilities.Statistics,
            options.ScheduleTimeZone);
    }

    public ProviderDescriptor Descriptor { get; }

    public event Action<JobChangeKinds>? Changed;

    /// <summary>Hangfire stores one-time jobs and the runs of recurring jobs the same way, so a change can be either.</summary>
    public void ReportChange(JobStorage storage)
    {
        if (ReferenceEquals(storage, _storage))
        {
            Changed?.Invoke(JobChangeKinds.Jobs | JobChangeKinds.Recurring);
        }
    }

    public TFeature? GetFeature<TFeature>() where TFeature : class => this as TFeature;

    public Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var servers = _storage.GetMonitoringApi().Servers().Count;
            return Task.FromResult(new ProviderHealth(true, servers == 0 ? "No Hangfire server is running" : $"{servers} server(s) running"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ProviderHealth(false, ex.Message));
        }
    }

    // ---- Functions -----------------------------------------------------------------------------

    /// <summary>
    /// The <see cref="JobFunctionAttribute"/> name, or the full type and method name so that methods in different types never
    /// share permissions.
    /// </summary>
    private static string FunctionNameOf(Job job) =>
        job.Method.GetCustomAttribute<JobFunctionAttribute>(inherit: false)?.Name ?? $"{job.Type.FullName}.{job.Method.Name}";

    /// <summary>A job whose class or method no longer exists can't be loaded; it still shows, under its stored name.</summary>
    private static string FunctionNameOf(Job? job, InvocationData? data) =>
        job is not null ? FunctionNameOf(job) : data is null ? "(unknown job)" : $"{data.Type?.Split(',')[0]}.{data.Method}";

    public Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<FunctionInfo>>(GetJobMethods()
            .Select(p => new FunctionInfo(p.Key, JobPriority.Normal, 0, null, null,
                _declared.Value.GetValueOrDefault(p.Key)?.ExampleArguments ?? HangfireArguments.Example(p.Value.Method)))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());

    /// <summary>Methods marked with [JobFunction], plus those the host already runs on a schedule.</summary>
    private Dictionary<string, (Type Type, MethodInfo Method)> GetJobMethods()
    {
        var result = _declared.Value.ToDictionary(p => p.Key, p => (p.Value.Type, p.Value.Method!), StringComparer.Ordinal);
        using var connection = _storage.GetConnection();
        foreach (var job in connection.GetRecurringJobs().Select(r => r.Job).Where(j => j is not null))
        {
            result.TryAdd(FunctionNameOf(job), (job.Type, job.Method));
        }

        return result;
    }

    private Job BuildJob(string function, string? argumentsJson)
    {
        if (!GetJobMethods().TryGetValue(function, out var target))
        {
            throw new JobPilotValidationException($"Hangfire has no job named '{function}'.");
        }

        return new Job(target.Type, target.Method, HangfireArguments.Parse(target.Method, argumentsJson)!);
    }

    // ---- Reading jobs --------------------------------------------------------------------------

    private sealed record Row(string Id, string Function, JobStatus Status, DateTimeOffset? At);

    /// <summary>The newest jobs in one state, already limited to the functions the caller may see.</summary>
    private IEnumerable<Row> Read(JobStatus status, IReadOnlyCollection<string>? allowedFunctions)
    {
        var api = _storage.GetMonitoringApi();
        var max = _options.MaxJobsPerState;
        IEnumerable<Row> Rows<T>(JobList<T> list, Func<T, (Job? Job, InvocationData? Data, DateTime? At)> read) =>
            from pair in list
            where pair.Value is not null // the job expired while it was being listed
            let item = read(pair.Value)
            select new Row(pair.Key, FunctionNameOf(item.Job, item.Data), status, Utc(item.At));

        var rows = status switch
        {
            JobStatus.Scheduled => Rows(api.ScheduledJobs(0, max), j => (j.Job, j.InvocationData, j.EnqueueAt)),
            JobStatus.Queued => api.Queues().SelectMany(q => Rows(api.EnqueuedJobs(q.Name, 0, max), j => (j.Job, j.InvocationData, j.EnqueuedAt))),
            JobStatus.Running => Rows(api.ProcessingJobs(0, max), j => (j.Job, j.InvocationData, j.StartedAt)),
            JobStatus.Succeeded => Rows(api.SucceededJobs(0, max), j => (j.Job, j.InvocationData, j.SucceededAt)),
            JobStatus.Failed => Rows(api.FailedJobs(0, max), j => (j.Job, j.InvocationData, j.FailedAt)),
            JobStatus.Cancelled => Rows(api.DeletedJobs(0, max), j => (j.Job, j.InvocationData, j.DeletedAt)),
            _ => Enumerable.Empty<Row>()
        };
        return allowedFunctions is null ? rows : rows.Where(r => allowedFunctions.Contains(r.Function));
    }

    private static readonly JobStatus[] AllStatuses =
    {
        JobStatus.Scheduled, JobStatus.Queued, JobStatus.Running, JobStatus.Succeeded, JobStatus.Failed, JobStatus.Cancelled
    };

    private static readonly JobStatus[] StartedStatuses = { JobStatus.Queued, JobStatus.Running, JobStatus.Succeeded, JobStatus.Failed, JobStatus.Cancelled };

    /// <summary>Which recurring job started this one. It never changes, so it's cached.</summary>
    private string? RecurringIdOf(IStorageConnection connection, string jobId) =>
        _cache.GetOrCreate($"jobpilot:hangfire:{jobId}", entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(10);
            var value = connection.GetJobParameter(jobId, RecurringJobIdParameter);
            return string.IsNullOrEmpty(value) ? null : SerializationHelper.Deserialize<string>(value);
        });

    private JobDetail? Load(string id)
    {
        JobDetailsDto? details;
        try
        {
            details = _storage.GetMonitoringApi().JobDetails(id);
        }
        catch (FormatException)
        {
            return null; // not an id this storage could have made
        }

        if (details is null || details.History.Count == 0)
        {
            return null;
        }

        var history = details.History; // newest first
        var current = history[0];
        var status = ToStatus(current.StateName);
        var processing = history.FirstOrDefault(h => h.StateName == ProcessingState.StateName);
        var scheduled = history.FirstOrDefault(h => h.StateName == ScheduledState.StateName);
        var failed = history.FirstOrDefault(h => h.StateName == FailedState.StateName);
        var finished = status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled;
        var started = Utc(processing?.CreatedAt);
        var finishedAt = finished ? Utc(current.CreatedAt) : null;
        var attempts = history.Count(h => h.StateName == ProcessingState.StateName);
        var showError = status is JobStatus.Failed or JobStatus.Scheduled; // scheduled with an error means it's waiting to retry

        TimeSpan? duration = null;
        if (status == JobStatus.Succeeded && long.TryParse(Data(current, "PerformanceDuration"), out var ms))
        {
            duration = TimeSpan.FromMilliseconds(ms);
        }
        else if (started is { } start && (finished || status == JobStatus.Running))
        {
            duration = (finishedAt ?? DateTimeOffset.UtcNow) - start;
        }

        using var connection = _storage.GetConnection();
        var recurringId = RecurringIdOf(connection, id);
        var description = connection.GetJobParameter(id, DescriptionParameter);
        var job = details.Job;
        var summary = new JobSummary(
            id,
            FunctionNameOf(job, details.InvocationData),
            string.IsNullOrEmpty(description) ? null : SerializationHelper.Deserialize<string>(description),
            status,
            status == JobStatus.Scheduled ? Utc(JobHelper.DeserializeNullableDateTime(Data(current, "EnqueueAt"))) ?? Utc(current.CreatedAt)
                : Utc(JobHelper.DeserializeNullableDateTime(Data(scheduled, "EnqueueAt"))) ?? Utc(details.CreatedAt),
            started,
            finishedAt,
            duration,
            attempts,
            Math.Max(attempts, 1 + RetriesOf(job)),
            showError ? Data(failed, "ExceptionMessage") : null,
            Data(processing, "ServerId"),
            false,
            recurringId is null ? null : "recurring:" + recurringId);
        return new JobDetail(summary, HangfireArguments.Format(job), Array.Empty<int>(), null,
            showError ? Data(failed, "ExceptionDetails") : null, Utc(details.CreatedAt), Utc(current.CreatedAt));
    }

    private static string? Data(StateHistoryDto? state, string key) =>
        state?.Data is { } data && data.TryGetValue(key, out var value) ? value : null;

    /// <summary>How often Hangfire retries this job: [AutomaticRetry] on the method, its class, or the global filter.</summary>
    private static int RetriesOf(Job? job) =>
        job is null ? 0 : JobFilterProviders.Providers.GetFilters(job).Select(f => f.Instance).OfType<AutomaticRetryAttribute>().LastOrDefault()?.Attempts ?? 0;

    private static JobStatus ToStatus(string state) => state switch
    {
        "Enqueued" => JobStatus.Queued,
        "Processing" => JobStatus.Running,
        "Succeeded" => JobStatus.Succeeded,
        "Failed" => JobStatus.Failed,
        "Deleted" => JobStatus.Cancelled,
        _ => JobStatus.Scheduled // Scheduled, and Awaiting (a continuation waiting for its parent)
    };

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } v ? new DateTimeOffset(v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}

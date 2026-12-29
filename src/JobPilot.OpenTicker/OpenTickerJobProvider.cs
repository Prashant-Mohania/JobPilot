using System.Reflection;
using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTicker.Utilities;
using OpenTicker.Utilities.Entities;
using OpenTicker.Utilities.Interfaces;
using OpenTicker.Utilities.Interfaces.Managers;
using OpenTicker.Utilities.Models;

namespace JobPilot.OpenTicker;

/// <summary>JobPilot provider backed by OpenTicker's persistence provider and managers.</summary>
public sealed partial class OpenTickerJobProvider<TTime, TCron> : IJobProvider, IFunctionCatalog, IOneTimeJobs, IRecurringJobs, IChainJobs,
    IJobStatistics, IHostController
    where TTime : TimeTickerEntity<TTime>, new()
    where TCron : CronTickerEntity, new()
{
    // Note: calls that can start a job right away (manager AddAsync/UpdateAsync) get CancellationToken.None.
    // OpenTicker queues the job's execution with that token, and a job must never be tied to the web request that created it.

    /// <summary>OpenTicker runs a chain's first job, its children and their children: three levels.</summary>
    public const int MaxChainSteps = 3;

    private readonly ITickerPersistenceProvider<TTime, TCron> _store;
    private readonly ITimeTickerManager<TTime> _timeManager;
    private readonly ICronTickerManager<TCron> _cronManager;
    private readonly IOpenTickerHostScheduler _host;
    private readonly IOpenTickerDispatcher? _dispatcher;
    private readonly SchedulerOptionsBuilder _scheduler;
    private readonly PastDayCache _pastDays;
    private readonly ILogger _logger;

    public OpenTickerJobProvider(IServiceProvider services, ILogger<OpenTickerJobProvider<TTime, TCron>> logger)
    {
        _store = services.GetService<ITickerPersistenceProvider<TTime, TCron>>()
                 ?? throw new InvalidOperationException("OpenTicker is not registered. Call services.AddOpenTicker(...) before AddOpenTickerProvider().");
        _timeManager = services.GetRequiredService<ITimeTickerManager<TTime>>();
        _cronManager = services.GetRequiredService<ICronTickerManager<TCron>>();
        _host = services.GetRequiredService<IOpenTickerHostScheduler>();
        _dispatcher = services.GetService<IOpenTickerDispatcher>();
        _scheduler = services.GetService<SchedulerOptionsBuilder>() ?? new SchedulerOptionsBuilder();
        _pastDays = services.GetRequiredService<PastDayCache>();
        _logger = logger;

        var version = typeof(TimeTickerEntity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        Descriptor = new ProviderDescriptor(
            "openticker",
            "OpenTicker",
            version.Split('+')[0],
            ProviderCapabilities.OneTimeJobs | ProviderCapabilities.RecurringJobs | ProviderCapabilities.PauseRecurring |
            ProviderCapabilities.Chains | ProviderCapabilities.CancelRunning | ProviderCapabilities.HostControl |
            ProviderCapabilities.RetryIntervals | ProviderCapabilities.Statistics,
            _scheduler.SchedulerTimeZone);
    }

    public ProviderDescriptor Descriptor { get; }

    public TFeature? GetFeature<TFeature>() where TFeature : class => this as TFeature;

    public async Task<ProviderHealth> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _store.CronTickersQuery().AsNoTracking().CountAsync(cancellationToken);
            return new ProviderHealth(true, _host.IsRunning ? "Running" : "Host stopped");
        }
        catch (Exception ex)
        {
            return new ProviderHealth(false, ex.Message);
        }
    }

    // ---- Functions -----------------------------------------------------------------------------

    public Task<IReadOnlyList<FunctionInfo>> GetFunctionsAsync(CancellationToken cancellationToken = default)
    {
        var requests = TickerFunctionProvider.TickerFunctionRequestInfos;
        IReadOnlyList<FunctionInfo> result = TickerFunctionProvider.TickerFunctions
            .Select(pair =>
            {
                requests.TryGetValue(pair.Key, out var request);
                return new FunctionInfo(
                    pair.Key,
                    OpenTickerMapping.ToPriority(pair.Value.Priority),
                    pair.Value.MaxConcurrency,
                    string.IsNullOrWhiteSpace(pair.Value.cronExpression) ? null : pair.Value.cronExpression,
                    string.IsNullOrWhiteSpace(request.RequestType) ? null : request.RequestType,
                    string.IsNullOrWhiteSpace(request.RequestExampleJson) ? null : request.RequestExampleJson);
            })
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Task.FromResult(result);
    }

    private static void EnsureFunctionExists(string function)
    {
        if (!TickerFunctionProvider.TickerFunctions.ContainsKey(function))
        {
            throw new JobPilotValidationException($"OpenTicker has no function named '{function}'.");
        }
    }

    // ---- Shared helpers ------------------------------------------------------------------------

    private static Guid ParseId(string id, string what = "Job")
    {
        if (!Guid.TryParse(id, out var guid))
        {
            throw new NotFoundException($"{what} not found.");
        }

        return guid;
    }

    private static T Check<T>(TickerResult<T> result, string action) where T : class
    {
        if (result.IsSucceeded)
        {
            return result.Result;
        }

        var ex = result.Exception;
        if (ex is global::OpenTicker.Utilities.Exceptions.TickerValidatorException)
        {
            throw new JobPilotValidationException(ex.Message, ex);
        }

        throw new JobPilotException($"OpenTicker could not {action}: {ex?.Message}", ex);
    }

    private static PagedResult<TOut> Page<TIn, TOut>(PaginationResult<TIn> page, Func<TIn, TOut> map) =>
        new(page.Items.Select(map).ToList(), page.TotalCount, page.PageNumber, page.PageSize);
}

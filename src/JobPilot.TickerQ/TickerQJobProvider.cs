using System.Reflection;
using JobPilot.Jobs;
using JobPilot.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces;
using TickerQ.Utilities.Interfaces.Managers;
using TickerQ.Utilities.Models;

namespace JobPilot.TickerQ;

/// <summary>JobPilot provider backed by TickerQ's persistence provider and managers.</summary>
public sealed partial class TickerQJobProvider<TTime, TCron> : IJobProvider, IFunctionCatalog, IOneTimeJobs, IRecurringJobs, IChainJobs,
    IJobStatistics, IHostController
    where TTime : TimeTickerEntity<TTime>, new()
    where TCron : CronTickerEntity, new()
{
    // Note: calls that can start a job right away (manager AddAsync/UpdateAsync) get CancellationToken.None.
    // TickerQ queues the job's execution with that token, and a job must never be tied to the web request that created it.

    /// <summary>TickerQ runs a chain's first job, its children and their children: three levels.</summary>
    public const int MaxChainSteps = 3;

    private readonly ITickerPersistenceProvider<TTime, TCron> _store;
    private readonly ITimeTickerManager<TTime> _timeManager;
    private readonly ICronTickerManager<TCron> _cronManager;
    private readonly ITickerQHostScheduler _host;
    private readonly ITickerQDispatcher? _dispatcher;
    private readonly SchedulerOptionsBuilder _scheduler;
    private readonly ILogger _logger;

    public TickerQJobProvider(IServiceProvider services, ILogger<TickerQJobProvider<TTime, TCron>> logger)
    {
        _store = services.GetService<ITickerPersistenceProvider<TTime, TCron>>()
                 ?? throw new InvalidOperationException("TickerQ is not registered. Call services.AddTickerQ(...) before AddTickerQProvider().");
        _timeManager = services.GetRequiredService<ITimeTickerManager<TTime>>();
        _cronManager = services.GetRequiredService<ICronTickerManager<TCron>>();
        _host = services.GetRequiredService<ITickerQHostScheduler>();
        _dispatcher = services.GetService<ITickerQDispatcher>();
        _scheduler = services.GetService<SchedulerOptionsBuilder>() ?? new SchedulerOptionsBuilder();
        _logger = logger;

        var version = typeof(TimeTickerEntity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        Descriptor = new ProviderDescriptor(
            "tickerq",
            "TickerQ",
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
                    TickerQMapping.ToPriority(pair.Value.Priority),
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
            throw new JobPilotValidationException($"TickerQ has no function named '{function}'.");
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
        if (ex is global::TickerQ.Utilities.Exceptions.TickerValidatorException)
        {
            throw new JobPilotValidationException(ex.Message, ex);
        }

        throw new JobPilotException($"TickerQ could not {action}: {ex?.Message}", ex);
    }

    private static PagedResult<TOut> Page<TIn, TOut>(PaginationResult<TIn> page, Func<TIn, TOut> map) =>
        new(page.Items.Select(map).ToList(), page.TotalCount, page.PageNumber, page.PageSize);
}

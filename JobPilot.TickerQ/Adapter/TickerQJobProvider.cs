using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;
using JobPilot.Abstractions.Providers;
using NCrontab;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;
using TickerQ.Utilities.Interfaces.Managers;

namespace JobPilot.TickerQ.Adapter;

public class TickerQJobProvider<TTime, TCron> : IJobProvider
    where TTime : TimeTickerEntity<TTime>, new()
    where TCron : CronTickerEntity, new()
{
    private readonly ITickerPersistenceProvider<TTime, TCron> _persistenceProvider;
    private readonly ITimeTickerManager<TTime> _timeManager;
    private readonly ICronTickerManager<TCron> _cronManager;
    private readonly ITickerQHostScheduler _scheduler;

    public TickerQJobProvider(
        ITickerPersistenceProvider<TTime, TCron> persistenceProvider,
        ITimeTickerManager<TTime> timeManager,
        ICronTickerManager<TCron> cronManager,
        ITickerQHostScheduler scheduler)
    {
        _persistenceProvider = persistenceProvider;
        _timeManager = timeManager;
        _cronManager = cronManager;
        _scheduler = scheduler;
    }

    public string DisplayName => "TickerQ";

    public bool IsConfigured => true; // Since DI resolved us, the dependencies exist.

    public async Task<IDictionary<JobStatus, int>> GetJobStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        var dict = new Dictionary<JobStatus, int>
        {
            { JobStatus.Succeeded, 0 },
            { JobStatus.Failed, 0 },
            { JobStatus.Processing, 0 },
            { JobStatus.Scheduled, 0 },
            { JobStatus.Deleted, 0 },
            { JobStatus.Enqueued, 0 }
        };

        var timeTickers = await _persistenceProvider.GetTimeTickers(null, cancellationToken);
        foreach (var t in timeTickers)
        {
            MapAndIncrement((int)t.Status, dict);
        }

        var cronOccurrences = await _persistenceProvider.GetAllCronTickerOccurrences(null, cancellationToken);
        foreach (var c in cronOccurrences)
        {
            MapAndIncrement((int)c.Status, dict);
        }

        return dict;
    }

    private void MapAndIncrement(int statusInt, IDictionary<JobStatus, int> dict)
    {
        switch (statusInt)
        {
            case (int)TickerStatus.Done:
            case (int)TickerStatus.DueDone:
                dict[JobStatus.Succeeded]++;
                break;
            case (int)TickerStatus.Failed:
                dict[JobStatus.Failed]++;
                break;
            case (int)TickerStatus.InProgress:
                dict[JobStatus.Processing]++;
                break;
            case (int)TickerStatus.Cancelled:
            case (int)TickerStatus.Skipped:
                dict[JobStatus.Deleted]++;
                break;
            case (int)TickerStatus.Idle:
            case (int)TickerStatus.Queued:
            default:
                dict[JobStatus.Enqueued]++;
                break;
        }
    }

    public async Task<IEnumerable<TimeChartPoint>> GetTimelineChartDataAsync(int days, CancellationToken cancellationToken = default)
    {
        var today = DateTime.UtcNow.Date;
        var startDate = today.AddDays(days); // days is usually negative (e.g. -14)

        var timeTickers = await _persistenceProvider.GetTimeTickers(x => x.ExecutionTime != null && x.ExecutionTime.Value.Date >= startDate, cancellationToken);
        var cronOccurrences = await _persistenceProvider.GetAllCronTickerOccurrences(x => x.ExecutionTime.Date >= startDate, cancellationToken);

        var points = new Dictionary<DateTime, TimeChartPoint>();
        for (int i = 0; i <= Math.Abs(days); i++)
        {
            var date = startDate.AddDays(i);
            points[date] = new TimeChartPoint
            {
                Date = date,
                Counts = new Dictionary<JobStatus, int>
                {
                    { JobStatus.Succeeded, 0 },
                    { JobStatus.Failed, 0 },
                    { JobStatus.Deleted, 0 }
                }
            };
        }

        foreach (var t in timeTickers)
        {
            var date = t.ExecutionTime!.Value.Date;
            if (points.TryGetValue(date, out var point))
            {
                MapChartStatus((int)t.Status, point.Counts);
            }
        }

        foreach (var c in cronOccurrences)
        {
            var date = c.ExecutionTime.Date;
            if (points.TryGetValue(date, out var point))
            {
                MapChartStatus((int)c.Status, point.Counts);
            }
        }

        return points.Values.OrderBy(p => p.Date);
    }

    private void MapChartStatus(int statusInt, IDictionary<JobStatus, int> counts)
    {
        switch (statusInt)
        {
            case (int)TickerStatus.Done:
            case (int)TickerStatus.DueDone:
                counts[JobStatus.Succeeded]++;
                break;
            case (int)TickerStatus.Failed:
                counts[JobStatus.Failed]++;
                break;
            case (int)TickerStatus.Cancelled:
            case (int)TickerStatus.Skipped:
                counts[JobStatus.Deleted]++;
                break;
        }
    }

    public async Task<IEnumerable<ServerInfo>> GetActiveServersAsync(CancellationToken cancellationToken = default)
    {
        var timeTickers = await _persistenceProvider.GetTimeTickers(x => x.LockedAt != null, cancellationToken);
        var cronOccurrences = await _persistenceProvider.GetAllCronTickerOccurrences(x => x.LockedAt != null, cancellationToken);

        var servers = new Dictionary<string, int>();

        foreach (var t in timeTickers)
        {
            if (string.IsNullOrEmpty(t.LockHolder)) continue;
            if (!servers.ContainsKey(t.LockHolder)) servers[t.LockHolder] = 0;
            servers[t.LockHolder]++;
        }

        foreach (var c in cronOccurrences)
        {
            if (string.IsNullOrEmpty(c.LockHolder)) continue;
            if (!servers.ContainsKey(c.LockHolder)) servers[c.LockHolder] = 0;
            servers[c.LockHolder]++;
        }

        return servers.Select(kv => new ServerInfo
        {
            Name = kv.Key,
            ActiveWorkers = kv.Value,
            Heartbeat = DateTime.UtcNow
        });
    }

    public async Task<DateTime?> GetNextOccurrenceAsync(CancellationToken cancellationToken = default)
    {
        var timeTickers = await _persistenceProvider.GetEarliestTimeTickers(cancellationToken);

        if (timeTickers.Length > 0)
        {
            return timeTickers.Select(x => x.ExecutionTime).Min();
        }

        return null;
    }

    public async Task<PaginatedList<JobInfo>> GetJobsAsync(JobStatus? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        Expression<Func<TTime, bool>> predicate = null!;
        if (status.HasValue)
        {
            var tickerStatus = MapJobStatusToTickerStatus(status.Value);
            predicate = t => t.Status == tickerStatus;
        }

        var result = await _persistenceProvider.GetTimeTickersPaginated(predicate, page, pageSize, cancellationToken);

        var jobInfos = result.Items.Select(t => new JobInfo
        {
            Id = t.Id.ToString(),
            FunctionName = t.Function,
            Description = t.Description ?? string.Empty,
            Status = MapRawStatus((int)t.Status),
            CreatedAt = t.CreatedAt,
            ExecutedAt = t.ExecutedAt,
            ExecutionTime = t.ExecutionTime,
            Metadata = new Dictionary<string, string>
            {
                { "ProviderName", "TickerQ" },
                { "Exception", t.ExceptionMessage ?? "" },
                { "Retries", t.Retries.ToString() },
                { "RetryCount", t.RetryCount.ToString() },
                { "ArgumentsJson", t.Request != null ? System.Text.Encoding.UTF8.GetString(t.Request) : "" }
            }
        }).ToList();

        return new PaginatedList<JobInfo>
        {
            TotalCount = result.TotalCount,
            PageIndex = page,
            PageSize = pageSize,
            Items = jobInfos
        };
    }

    public async Task<PaginatedList<JobInfo>> GetRecentGlobalHistoryAsync(int pageSize = 10, CancellationToken cancellationToken = default)
    {
        // 1. Get recent Time Tickers
        var timeResult = await _persistenceProvider.GetTimeTickersPaginated(null, 1, pageSize, cancellationToken);
        var timeJobs = timeResult.Items.Select(t => new JobInfo
        {
            Id = t.Id.ToString(),
            FunctionName = t.Function,
            Description = t.Description ?? string.Empty,
            Status = MapRawStatus((int)t.Status),
            CreatedAt = t.CreatedAt,
            ExecutedAt = t.ExecutedAt,
            ExecutionTime = t.ExecutionTime,
            Metadata = new Dictionary<string, string>
            {
                { "ProviderName", "TickerQ" },
                { "Type", "OneTime" },
                { "ArgumentsJson", t.Request != null ? System.Text.Encoding.UTF8.GetString(t.Request) : "" }
            }
        });

        // 2. Get recent Cron Occurrences
        var cronResult = await _persistenceProvider.GetAllCronTickerOccurrencesPaginated(null, 1, pageSize, cancellationToken);
        var cronJobs = cronResult.Items.Select(o => new JobInfo
        {
            Id = o.Id.ToString(),
            FunctionName = o.CronTicker?.Function ?? "Cron Job",
            Description = o.CronTicker?.Description ?? string.Empty,
            Status = MapRawStatus((int)o.Status),
            CreatedAt = o.ExecutedAt ?? DateTime.MinValue, 
            ExecutedAt = o.ExecutedAt,
            ExecutionTime = o.ExecutionTime,
            Metadata = new Dictionary<string, string>
            {
                { "ProviderName", "TickerQ" },
                { "Type", "Recurring" },
                { "CronTickerId", o.CronTickerId.ToString() }
            }
        });

        // 3. Merge, Sort & Take
        var merged = timeJobs.Concat(cronJobs)
            .OrderByDescending(j => j.ExecutedAt ?? j.ExecutionTime ?? DateTime.MinValue)
            .Take(pageSize)
            .ToList();

        return new PaginatedList<JobInfo>
        {
            TotalCount = merged.Count, // This is just the page count for simple monitoring
            PageIndex = 1,
            PageSize = pageSize,
            Items = merged
        };
    }

    public Task<JobInfo?> GetJobByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<JobInfo?>(null);
    }

    public async Task<string> CreateJobAsync(JobRequest request, CancellationToken cancellationToken = default)
    {
        var ticker = new TTime
        {
            Function = request.FunctionName,
            Description = request.Description,
            ExecutionTime = request.ExecutionTime,
            Retries = request.Retries,
            Request = request.ArgumentsJson != null ? System.Text.Encoding.UTF8.GetBytes(request.ArgumentsJson) : null
        };

        var result = await _timeManager.AddAsync(ticker, cancellationToken);
        return result.Result?.Id.ToString() ?? string.Empty;
    }

    public async Task UpdateJobAsync(string id, JobRequest request, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var guid)) return;

        var existing = await _persistenceProvider.GetTimeTickerById(guid, cancellationToken);
        if (existing == null) throw new Exception($"Time ticker with ID {id} not found.");

        existing.Function = request.FunctionName;
        existing.Description = request.Description;
        existing.ExecutionTime = request.ExecutionTime;
        existing.Retries = request.Retries;
        existing.Request = request.ArgumentsJson != null ? System.Text.Encoding.UTF8.GetBytes(request.ArgumentsJson) : null;

        var result = await _timeManager.UpdateAsync(existing, cancellationToken);
        if (!result.IsSucceeded)
        {
            throw result.Exception ?? new Exception("Failed to update time ticker");
        }
    }

    public async Task DeleteJobAsync(string id, CancellationToken cancellationToken = default)
    {
        if (Guid.TryParse(id, out var guid))
        {
            await _timeManager.DeleteAsync(guid, cancellationToken);
        }
    }

    public Task<HostStatusInfo> GetHostStatusAsync(CancellationToken cancellationToken = default)
    {
        var isRunning = _scheduler != null && _scheduler.IsRunning;
        return Task.FromResult(new HostStatusInfo
        {
            State = isRunning ? HostState.Running : HostState.Stopped,
            HostName = Environment.MachineName,
            Message = isRunning ? "TickerQ Scheduler Host is actively running" : "TickerQ Scheduler Host is stopped"
        });
    }

    public async Task ControlHostAsync(string action, CancellationToken cancellationToken = default)
    {
        if (_scheduler == null) return;

        if (string.Equals(action, "start", StringComparison.OrdinalIgnoreCase))
        {
            await _scheduler.StartAsync(cancellationToken);
        }
        else if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase))
        {
            await _scheduler.StopAsync(cancellationToken);
        }
        else if (string.Equals(action, "restart", StringComparison.OrdinalIgnoreCase))
        {
            await _scheduler.StopAsync(cancellationToken);
            await _scheduler.StartAsync(cancellationToken);
        }
    }

    public async Task CancelJobAsync(string id, CancellationToken cancellationToken = default)
    {
        if (Guid.TryParse(id, out var guid))
        {
            TickerCancellationTokenManager.RequestTickerCancellationById(guid);
            await _timeManager.DeleteAsync(guid, cancellationToken);
        }
    }

    public async Task DeleteJobsBatchAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var guids = ids.Select(i => Guid.TryParse(i, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        if (guids.Any())
        {
            await _timeManager.DeleteBatchAsync(guids, cancellationToken);
        }
    }

    public async Task ToggleRecurringJobAsync(string id, bool enabled, CancellationToken cancellationToken = default)
    {
        if (Guid.TryParse(id, out var guid))
        {
            var existing = await _persistenceProvider.GetCronTickerById(guid, cancellationToken);
            if (existing != null)
            {
                var cleanDesc = (existing.Description ?? string.Empty).Replace("[DISABLED]", "").Trim();
                existing.Description = enabled ? cleanDesc : $"[DISABLED] {cleanDesc}";
                await _cronManager.UpdateAsync(existing, cancellationToken);
            }
        }
    }

    public async Task<PaginatedList<RecurringJobOccurrenceInfo>> GetRecurringJobOccurrencesAsync(string id, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var cronTickerId))
        {
            return new PaginatedList<RecurringJobOccurrenceInfo>();
        }

        var result = await _persistenceProvider.GetAllCronTickerOccurrencesPaginated(x => x.CronTickerId == cronTickerId, page, pageSize, cancellationToken);

        return new PaginatedList<RecurringJobOccurrenceInfo>
        {
            TotalCount = result.TotalCount,
            PageIndex = result.PageNumber,
            PageSize = result.PageSize,
            Items = result.Items.Select(o => new RecurringJobOccurrenceInfo
            {
                Id = o.Id.ToString(),
                CronTickerId = o.CronTickerId.ToString(),
                Status = MapRawStatus((int)o.Status),
                ExecutedAt = o.ExecutedAt ?? DateTime.MinValue,
                DurationMs = o.ElapsedTime,
                ExceptionMessage = o.ExceptionMessage ?? string.Empty,
                DiagnosticMessage = o.SkippedReason ?? string.Empty
            })
        };
    }

    public async Task DeleteRecurringJobOccurrenceAsync(string occurrenceId, CancellationToken cancellationToken = default)
    {
        if (Guid.TryParse(occurrenceId, out var guid))
        {
            await _persistenceProvider.RemoveCronTickerOccurrences(new[] { guid }, cancellationToken);
        }
    }

    public async Task<PaginatedList<RecurringJobInfo>> GetRecurringJobsAsync(int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var result = await _persistenceProvider.GetCronTickersPaginated(null, page, pageSize, cancellationToken);
        var now = DateTime.UtcNow;

        var recurringInfos = new List<RecurringJobInfo>();
        foreach (var c in result.Items)
        {
            var isDisabled = c.Description?.StartsWith("[DISABLED]", StringComparison.OrdinalIgnoreCase) == true;
            var cleanDesc = isDisabled && c.Description != null && c.Description.Length >= 10 
                ? c.Description[10..].Trim() 
                : (c.Description ?? string.Empty);

            DateTime? nextExecution = null;
            if (!isDisabled)
            {
                try
                {
                    var schedule = CrontabSchedule.TryParse(c.Expression, new CrontabSchedule.ParseOptions { IncludingSeconds = true });
                    nextExecution = schedule?.GetNextOccurrence(now);
                }
                catch { }
            }

            var lastOccurrences = await _persistenceProvider.GetAllCronTickerOccurrences(x => x.CronTickerId == c.Id && x.Status == TickerStatus.Done, cancellationToken);
            var lastExecution = lastOccurrences.OrderByDescending(x => x.ExecutionTime).FirstOrDefault()?.ExecutionTime;

            recurringInfos.Add(new RecurringJobInfo
            {
                Id = c.Id.ToString(),
                FunctionName = c.Function,
                Description = cleanDesc,
                CronExpression = c.Expression,
                NextExecution = nextExecution,
                LastExecution = lastExecution ?? c.CreatedAt,
                IsEnabled = !isDisabled,
                Metadata = new Dictionary<string, string>
                {
                    { "ProviderName", "TickerQ" },
                    { "Retries", c.Retries.ToString() },
                    { "ArgumentsJson", c.Request != null ? System.Text.Encoding.UTF8.GetString(c.Request) : "" }
                }
            });
        }

        return new PaginatedList<RecurringJobInfo>
        {
            TotalCount = result.TotalCount,
            PageIndex = page,
            PageSize = pageSize,
            Items = recurringInfos
        };
    }

    public async Task<string> CreateRecurringJobAsync(RecurringJobRequest request, CancellationToken cancellationToken = default)
    {
        var ticker = new TCron
        {
            Id = Guid.NewGuid(),
            Function = request.FunctionName,
            Description = request.Description,
            Expression = request.CronExpression,
            Retries = request.Retries,
            RetryIntervals = request.RetryIntervals,
            Request = request.ArgumentsJson != null ? System.Text.Encoding.UTF8.GetBytes(request.ArgumentsJson) : null
        };

        var result = await _cronManager.AddAsync(ticker, cancellationToken);
        if (!result.IsSucceeded)
        {
            throw result.Exception ?? new Exception("Failed to create cron job");
        }
        return result.Result.Id.ToString();
    }

    public async Task UpdateRecurringJobAsync(string id, RecurringJobRequest request, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var guid)) return;

        var existing = await _persistenceProvider.GetCronTickerById(guid, cancellationToken);
        if (existing == null) throw new Exception($"Cron ticker with ID {id} not found.");

        existing.Function = request.FunctionName;
        existing.Description = request.Description;
        existing.Expression = request.CronExpression;
        existing.Retries = request.Retries;
        existing.Request = request.ArgumentsJson != null ? System.Text.Encoding.UTF8.GetBytes(request.ArgumentsJson) : null;

        var result = await _cronManager.UpdateAsync(existing, cancellationToken);
        if (!result.IsSucceeded)
        {
            throw result.Exception ?? new Exception("Failed to update cron job");
        }
    }

    public async Task DeleteRecurringJobAsync(string id, CancellationToken cancellationToken = default)
    {
        if (Guid.TryParse(id, out var guid))
        {
            await _cronManager.DeleteAsync(guid, cancellationToken);
        }
    }

    public async Task TriggerRecurringJobAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var guid)) return;

        var now = DateTime.UtcNow;
        var onDemandOccurrence = new CronTickerOccurrenceEntity<TCron>
        {
            Id = Guid.NewGuid(),
            Status = TickerStatus.Idle,
            ExecutionTime = now,
            LockedAt = null,
            CronTickerId = guid
        };

        await _persistenceProvider.InsertCronTickerOccurrences(new[] { onDemandOccurrence }, cancellationToken);
        _scheduler.RestartIfNeeded(now);
    }

    public Task<IEnumerable<string>> GetAvailableFunctionsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IEnumerable<string>>(TickerFunctionProvider.TickerFunctions.Keys);
    }

    public async Task<PaginatedList<ChainJobInfo>> GetChainJobsAsync(int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var result = await _persistenceProvider.GetTimeTickersPaginated(null, page, pageSize, cancellationToken);

        var chainInfos = new List<ChainJobInfo>();
        foreach (var t in result.Items)
        {
            if (t.Children != null && t.Children.Any())
            {
                chainInfos.Add(new ChainJobInfo
                {
                    Id = t.Id.ToString(),
                    Name = t.Function,
                    Description = t.Description ?? string.Empty,
                    ParentService = string.Empty,
                    Depth = 1,
                    TotalServices = t.Children.Count + 1,
                    LastExecution = t.ExecutedAt,
                    LastJobStatus = MapRawStatus((int)t.Status)
                });
            }
        }

        var pagedItems = chainInfos.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new PaginatedList<ChainJobInfo>
        {
            TotalCount = chainInfos.Count,
            PageIndex = page,
            PageSize = pageSize,
            Items = pagedItems
        };
    }

    public async Task<string> CreateChainJobAsync(ChainJobRequest request, CancellationToken cancellationToken = default)
    {
        var rootTicker = new TTime
        {
            Function = request.BaseFunctionName,
            Description = request.Description,
            Request = !string.IsNullOrEmpty(request.BaseArgumentsJson) ? System.Text.Encoding.UTF8.GetBytes(request.BaseArgumentsJson) : null,
            Children = new List<TTime>()
        };

        if (request.Steps != null && request.Steps.Any())
        {
            var orderedSteps = request.Steps.OrderBy(x => x.Order).ToList();
            var currentParent = rootTicker;

            foreach (var step in orderedSteps)
            {
                var stepTicker = new TTime
                {
                    Function = step.FunctionName,
                    RunCondition = (RunCondition)step.RunCondition,
                    Request = !string.IsNullOrEmpty(step.ArgumentsJson) ? System.Text.Encoding.UTF8.GetBytes(step.ArgumentsJson) : null,
                    Children = new List<TTime>()
                };

                currentParent.Children.Add(stepTicker);
                currentParent = stepTicker;
            }
        }

        var result = await _timeManager.AddAsync(rootTicker, cancellationToken);
        return result.Result?.Id.ToString() ?? string.Empty;
    }

    public Task UpdateChainJobAsync(string id, ChainJobRequest request, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public Task TriggerChainJobAsync(string id, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public async Task DeleteChainJobAsync(string id, CancellationToken cancellationToken = default)
    {
        await DeleteJobAsync(id, cancellationToken);
    }

    public async Task<PaginatedList<JobInfo>> GetRecurringJobHistoryAsync(string id, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var cronTickerId))
        {
            return new PaginatedList<JobInfo>();
        }

        var result = await _persistenceProvider.GetAllCronTickerOccurrencesPaginated(x => x.CronTickerId == cronTickerId, page, pageSize, cancellationToken);

        return new PaginatedList<JobInfo>
        {
            TotalCount = result.TotalCount,
            PageIndex = result.PageNumber,
            PageSize = result.PageSize,
            Items = result.Items.Select(o => new JobInfo
            {
                Id = o.Id.ToString(),
                FunctionName = o.CronTicker?.Function ?? "Cron Job",
                Description = o.CronTicker?.Description ?? string.Empty,
                Status = MapRawStatus((int)o.Status),
                ExecutionTime = o.ExecutionTime,
                ExecutedAt = o.ExecutedAt,
                Metadata = new Dictionary<string, string>
                {
                    { "ElapsedTime", o.ElapsedTime.ToString() },
                    { "RetryCount", o.RetryCount.ToString() },
                    { "Exception", o.ExceptionMessage ?? string.Empty },
                    { "SkippedReason", o.SkippedReason ?? string.Empty }
                }
            })
        };
    }

    private TickerStatus MapJobStatusToTickerStatus(JobStatus status)
    {
        return status switch
        {
            JobStatus.Scheduled => TickerStatus.DueDone,
            JobStatus.Succeeded => TickerStatus.Done,
            JobStatus.Failed => TickerStatus.Failed,
            JobStatus.Deleted => TickerStatus.Cancelled,
            JobStatus.Processing => TickerStatus.InProgress,
            _ => TickerStatus.Idle
        };
    }

    private JobStatus MapRawStatus(int statusInt)
    {
        return statusInt switch
        {
            (int)TickerStatus.DueDone => JobStatus.Scheduled,
            (int)TickerStatus.Done => JobStatus.Succeeded,
            (int)TickerStatus.Failed => JobStatus.Failed,
            (int)TickerStatus.Cancelled => JobStatus.Deleted,
            (int)TickerStatus.Skipped => JobStatus.Deleted,
            (int)TickerStatus.InProgress => JobStatus.Processing,
            _ => JobStatus.Enqueued
        };
    }
}

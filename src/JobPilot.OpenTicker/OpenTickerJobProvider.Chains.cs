using JobPilot.Jobs;
using JobPilot.Providers;
using OpenTicker.Utilities.Enums;
using OpenTicker.Utilities.Interfaces;
using static JobPilot.OpenTicker.OpenTickerMapping;

namespace JobPilot.OpenTicker;

/// <summary>
/// A chain is a OpenTicker time ticker with children. JobPilot models it as a straight line: each step is the
/// only child of the step before it. The chain's name (and optional description) live in the first job's description.
/// </summary>
public sealed partial class OpenTickerJobProvider<TTime, TCron>
{
    private const string NameSeparator = " — ";

    async Task<PagedResult<ChainSummary>> IChainJobs.QueryAsync(ChainQuery query, CancellationToken cancellationToken)
    {
        var q = FilterTime(_store.TimeTickersQuery().AsNoTracking(), query)
            .Where(t => t.ParentId == null && t.Children.Any());
        var page = await q.OrderByDescending(t => t.ExecutionTime).ToPaginatedAsync(query.SafePage, query.SafePageSize, cancellationToken);

        var summaries = new List<ChainSummary>();
        foreach (var root in page.Items)
        {
            var detail = await LoadChainAsync(root.Id, cancellationToken);
            if (detail is not null)
            {
                summaries.Add(detail.Summary);
            }
        }

        return new PagedResult<ChainSummary>(summaries, page.TotalCount, page.PageNumber, page.PageSize);
    }

    Task<ChainDetail?> IChainJobs.GetAsync(string id, CancellationToken cancellationToken) =>
        Guid.TryParse(id, out var guid) ? LoadChainAsync(guid, cancellationToken) : Task.FromResult<ChainDetail?>(null);

    async Task<string> IChainJobs.CreateAsync(ChainRequest request, CancellationToken cancellationToken)
    {
        var root = BuildChain(request, Guid.NewGuid());
        var created = Check(await _timeManager.AddAsync(root, CancellationToken.None), "create the chain");
        return created.Id.ToString();
    }

    async Task IChainJobs.UpdateAsync(string id, ChainRequest request, CancellationToken cancellationToken)
    {
        var guid = ParseId(id, "Chain");
        var existing = await LoadChainAsync(guid, cancellationToken) ?? throw new NotFoundException("Chain not found.");
        if (existing.Summary.Status != JobStatus.Scheduled)
        {
            throw new JobPilotValidationException("This chain has already started. Use Run chain to start a new copy with changes.");
        }

        var root = BuildChain(request, guid);
        var oldIds = existing.Steps.Select(s => Guid.Parse(s.Id)).ToList();
        var removed = await _timeManager.DeleteBatchAsync(oldIds, cancellationToken);
        if (!removed.IsSucceeded)
        {
            throw new JobPilotException("OpenTicker could not replace the chain: " + removed.Exception?.Message, removed.Exception);
        }

        Check(await _timeManager.AddAsync(root, CancellationToken.None), "replace the chain");
    }

    async Task<string> IChainJobs.TriggerAsync(string id, CancellationToken cancellationToken)
    {
        var existing = await LoadChainAsync(ParseId(id, "Chain"), cancellationToken) ?? throw new NotFoundException("Chain not found.");
        var steps = existing.Steps.OrderBy(s => s.Order).ToList();
        var request = new ChainRequest
        {
            Name = existing.Summary.Name,
            Description = existing.Summary.Description,
            RootFunction = steps[0].Function,
            RootArgumentsJson = steps[0].ArgumentsJson,
            Steps = steps.Skip(1).Select(s => new ChainStepRequest { Function = s.Function, Condition = s.Condition, ArgumentsJson = s.ArgumentsJson }).ToList()
        };

        var root = BuildChain(request, Guid.NewGuid());
        var created = Check(await _timeManager.AddAsync(root, CancellationToken.None), "run the chain");
        return created.Id.ToString();
    }

    async Task IChainJobs.DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var guid = ParseId(id, "Chain");
        var detail = await LoadChainAsync(guid, cancellationToken) ?? throw new NotFoundException("Chain not found.");
        var ids = detail.Steps.Select(s => Guid.Parse(s.Id)).ToList();
        var result = await _timeManager.DeleteBatchAsync(ids, cancellationToken);
        if (!result.IsSucceeded)
        {
            throw new JobPilotException("OpenTicker could not delete the chain: " + result.Exception?.Message, result.Exception);
        }
    }

    private TTime BuildChain(ChainRequest request, Guid rootId)
    {
        if (request.Steps.Count + 1 > MaxChainSteps)
        {
            throw new JobPilotValidationException($"OpenTicker chains can have at most {MaxChainSteps} steps.");
        }

        EnsureFunctionExists(request.RootFunction);
        foreach (var step in request.Steps)
        {
            EnsureFunctionExists(step.Function);
        }

        var root = new TTime
        {
            Id = rootId,
            Function = request.RootFunction,
            Description = string.IsNullOrWhiteSpace(request.Description) ? request.Name.Trim() : request.Name.Trim() + NameSeparator + request.Description.Trim(),
            ExecutionTime = request.RunAt?.UtcDateTime,
            Request = EncodeArguments(request.RootArgumentsJson)
        };

        var parent = root;
        foreach (var step in request.Steps)
        {
            var child = new TTime
            {
                Id = Guid.NewGuid(),
                Function = step.Function,
                Description = string.Empty,
                RunCondition = ToRunCondition(step.Condition),
                Request = EncodeArguments(step.ArgumentsJson)
            };
            parent.Children = new List<TTime> { child };
            parent = child;
        }

        return root;
    }

    private async Task<ChainDetail?> LoadChainAsync(Guid rootId, CancellationToken cancellationToken)
    {
        var root = await _store.TimeTickersQuery().AsNoTracking().Where(t => t.Id == rootId && t.ParentId == null).FirstOrDefaultAsync(cancellationToken);
        if (root is null)
        {
            return null;
        }

        // Walk the levels breadth-first (OpenTicker supports three).
        var levels = new List<List<TTime>> { new() { root } };
        for (var depth = 1; depth < MaxChainSteps + 2; depth++)
        {
            var parentIds = levels[^1].Select(t => (Guid?)t.Id).ToList();
            var children = await _store.TimeTickersQuery().AsNoTracking().Where(t => parentIds.Contains(t.ParentId)).ToArrayAsync(cancellationToken);
            if (children.Length == 0)
            {
                break;
            }

            levels.Add(children.OrderBy(c => c.CreatedAt).ToList());
        }

        if (levels.Count == 1)
        {
            return null; // a single job, not a chain
        }

        var steps = new List<ChainStepInfo>();
        for (var depth = 0; depth < levels.Count; depth++)
        {
            foreach (var t in levels[depth])
            {
                var status = ToJobStatus(t.Status);
                var (error, _) = ParseError(t.ExceptionMessage);
                steps.Add(new ChainStepInfo(
                    t.Id.ToString(),
                    depth,
                    t.Function,
                    depth == 0 ? StepCondition.OnSuccess : ToStepCondition(t.RunCondition),
                    status,
                    Duration(t.ElapsedTime),
                    status == JobStatus.Skipped ? t.SkippedReason : error,
                    DecodeArguments(t.Request)));
            }
        }

        var (name, description) = SplitName(root.Description);
        var overall = OverallStatus(steps);
        var lastRun = levels.SelectMany(l => l).Where(t => t.ExecutedAt is not null).Select(t => Utc(t.ExecutedAt!.Value)).DefaultIfEmpty().Max();
        return new ChainDetail(
            new ChainSummary(root.Id.ToString(), name, description, steps.Count, overall, Utc(root.ExecutionTime),
                lastRun == default ? null : lastRun),
            steps);
    }

    private static JobStatus OverallStatus(IReadOnlyList<ChainStepInfo> steps)
    {
        var statuses = steps.Select(s => s.Status ?? JobStatus.Scheduled).ToList();
        if (statuses.Contains(JobStatus.Running) || statuses.Contains(JobStatus.Queued)) return JobStatus.Running;
        if (statuses[0] == JobStatus.Scheduled) return JobStatus.Scheduled;
        if (statuses.Contains(JobStatus.Failed)) return JobStatus.Failed;
        if (statuses.Contains(JobStatus.Cancelled)) return JobStatus.Cancelled;
        if (statuses.All(s => s is JobStatus.Succeeded or JobStatus.Skipped)) return JobStatus.Succeeded;
        return statuses.Contains(JobStatus.Scheduled) ? JobStatus.Running : JobStatus.Succeeded;
    }

    private static (string Name, string? Description) SplitName(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return ("Untitled chain", null);
        }

        var index = stored.IndexOf(NameSeparator, StringComparison.Ordinal);
        return index < 0 ? (stored, null) : (stored[..index], stored[(index + NameSeparator.Length)..]);
    }
}

using JobPilot.Jobs;
using JobPilot.Providers;

namespace JobPilot.Web.Live;

/// <summary>Keeps chains current from the reported changes to their steps.</summary>
internal static class LiveChains
{
    public static PagedResult<ChainSummary> Apply(PagedResult<ChainSummary> page, JobChange change, string? search)
    {
        if (change.Chain is { } chain)
        {
            var summary = chain.Summary with { Steps = chain.Steps };
            var known = page.Items.Any(c => c.Id == summary.Id);
            var belongs = !change.Removed && (known || Matches(summary, search?.Trim()));
            return known || belongs
                ? LivePage.Put(page, summary, c => c.Id, belongs, (a, b) => Nullable.Compare(b.ScheduledFor, a.ScheduledFor), isNew: change.IsNew)
                : page;
        }

        return change is { Job: { } step, Removed: false } && page.Items.Any(c => c.Steps.Any(s => s.Id == step.Id))
            ? page with { Items = page.Items.Select(c => Apply(c, step)).ToList() }
            : page;
    }

    /// <summary>The open chain, or null when it was removed.</summary>
    public static ChainDetail? Apply(ChainDetail open, JobChange change)
    {
        if (change.Chain is { } chain)
        {
            return chain.Summary.Id != open.Summary.Id ? open
                : change.Removed ? null
                // Arguments aren't part of a change. They stay as loaded for steps that are still there.
                : chain with { Steps = chain.Steps.Select(s => s with { ArgumentsJson = open.Steps.FirstOrDefault(o => o.Id == s.Id)?.ArgumentsJson }).ToList() };
        }

        if (change is not { Job: { } step, Removed: false } || !open.Steps.Any(s => s.Id == step.Id))
        {
            return open;
        }

        var summary = Apply(open.Summary with { Steps = open.Steps }, step);
        return new ChainDetail(summary, summary.Steps);
    }

    private static ChainSummary Apply(ChainSummary chain, JobSummary step)
    {
        if (!chain.Steps.Any(s => s.Id == step.Id))
        {
            return chain;
        }

        var steps = chain.Steps.Select(s => s.Id != step.Id ? s : s with { Status = step.Status, Duration = step.Duration, Error = step.Error }).ToList();
        var lastRun = step.FinishedAt is { } at && (chain.LastRunAt is null || at > chain.LastRunAt) ? at : chain.LastRunAt;
        return chain with { Steps = steps, Status = ChainSummary.StatusOf(steps), LastRunAt = lastRun };
    }

    private static bool Matches(ChainSummary chain, string? search) =>
        string.IsNullOrEmpty(search) || chain.Id == search || LiveText.Contains(chain.Name, search) || LiveText.Contains(chain.Description, search) ||
        chain.Steps.Count > 0 && LiveText.Contains(chain.Steps[0].Function, search);
}

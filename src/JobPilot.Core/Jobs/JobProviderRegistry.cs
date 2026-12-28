using JobPilot.Providers;

namespace JobPilot.Jobs;

public interface IJobProviderRegistry
{
    IReadOnlyList<IJobProvider> Providers { get; }

    /// <summary>The provider with this key, or the first registered one when <paramref name="key"/> is null.</summary>
    IJobProvider Get(string? key = null);
}

internal sealed class JobProviderRegistry : IJobProviderRegistry
{
    public JobProviderRegistry(IEnumerable<IJobProvider> providers)
    {
        Providers = providers.ToList();
        var duplicate = Providers.GroupBy(p => p.Descriptor.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"More than one JobPilot provider uses the key '{duplicate.Key}'.");
        }
    }

    public IReadOnlyList<IJobProvider> Providers { get; }

    public IJobProvider Get(string? key = null)
    {
        if (Providers.Count == 0)
        {
            throw new InvalidOperationException("No JobPilot provider is registered. Call AddOpenTickerProvider(), AddQuartzProvider() or AddHangfireProvider() when adding JobPilot.");
        }

        if (string.IsNullOrEmpty(key))
        {
            return Providers[0];
        }

        return Providers.FirstOrDefault(p => string.Equals(p.Descriptor.Key, key, StringComparison.OrdinalIgnoreCase))
               ?? throw new NotFoundException($"No provider with key '{key}'.");
    }
}

using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Access;

/// <summary>
/// Decides what a caller may do with a function. A function is in scope when the caller sees all groups,
/// or the function belongs to one of their groups. Ungrouped functions are only visible to callers who see all groups.
/// Within scope, the first role rule whose pattern matches the function decides; no match means no access.
/// </summary>
public sealed class JobPilotAuthorizer
{
    private static readonly ConcurrentDictionary<string, Regex> Patterns = new(StringComparer.Ordinal);

    private readonly FunctionGroupIndex _groups;

    public JobPilotAuthorizer(FunctionGroupIndex groups)
    {
        _groups = groups;
    }

    public async Task<Permission> GetPermissionsAsync(JobPilotAccess access, string function, CancellationToken cancellationToken = default)
    {
        var groups = await _groups.GetGroupsForAsync(function, cancellationToken);
        return Evaluate(access, function, groups);
    }

    public async Task<bool> CanAsync(JobPilotAccess access, Permission permission, string function, CancellationToken cancellationToken = default)
    {
        var granted = await GetPermissionsAsync(access, function, cancellationToken);
        return (granted & permission) == permission;
    }

    public async Task DemandAsync(JobPilotAccess access, Permission permission, string function, CancellationToken cancellationToken = default)
    {
        if (!await CanAsync(access, permission, function, cancellationToken))
        {
            throw new ForbiddenException($"You don't have {permission} permission for {function}.");
        }
    }

    /// <summary>
    /// The functions (from <paramref name="allFunctions"/>) the caller may see, or null when they may see everything.
    /// Functions not in the catalog (for example jobs of a removed function) stay visible only to unrestricted callers.
    /// </summary>
    public async Task<IReadOnlyCollection<string>?> GetAllowedFunctionsAsync(JobPilotAccess access, IEnumerable<string> allFunctions,
        Permission permission = Permission.View, CancellationToken cancellationToken = default)
    {
        if (access.SeesAllGroups && access.Role.Rules.Count > 0 && access.Role.Rules[0].Pattern == "*" &&
            (access.Role.Rules[0].Permissions & permission) == permission)
        {
            return null;
        }

        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in allFunctions)
        {
            if (await CanAsync(access, permission, function, cancellationToken))
            {
                allowed.Add(function);
            }
        }

        return allowed;
    }

    internal static Permission Evaluate(JobPilotAccess access, string function, IReadOnlyCollection<string> functionGroups)
    {
        if (!access.SeesAllGroups && !functionGroups.Any(access.GroupIds.Contains))
        {
            return Permission.None;
        }

        foreach (var rule in access.Role.Rules)
        {
            if (Matches(function, rule.Pattern))
            {
                return rule.Permissions;
            }
        }

        return Permission.None;
    }

    public static bool Matches(string function, string pattern)
    {
        if (pattern == "*")
        {
            return true;
        }

        var regex = Patterns.GetOrAdd(pattern, p =>
            new Regex("^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled));
        return regex.IsMatch(function);
    }
}

/// <summary>Maps function names to the job groups that contain them. Cached; call <see cref="Invalidate"/> after group changes.</summary>
public sealed class FunctionGroupIndex
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile IReadOnlyDictionary<string, IReadOnlyCollection<string>>? _index;

    public FunctionGroupIndex(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<IReadOnlyCollection<string>> GetGroupsForAsync(string function, CancellationToken cancellationToken = default)
    {
        var index = await GetIndexAsync(cancellationToken);
        return index.TryGetValue(function, out var groups) ? groups : Array.Empty<string>();
    }

    public void Invalidate() => _index = null;

    private async Task<IReadOnlyDictionary<string, IReadOnlyCollection<string>>> GetIndexAsync(CancellationToken cancellationToken)
    {
        var index = _index;
        if (index is not null)
        {
            return index;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_index is not null)
            {
                return _index;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IJobGroupStore>();
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in await store.ListAsync(cancellationToken))
            {
                foreach (var function in group.AllFunctions)
                {
                    if (!map.TryGetValue(function, out var list))
                    {
                        map[function] = list = new List<string>();
                    }

                    list.Add(group.Id);
                }
            }

            _index = map.ToDictionary(p => p.Key, p => (IReadOnlyCollection<string>)p.Value, StringComparer.OrdinalIgnoreCase);
            return _index;
        }
        finally
        {
            _lock.Release();
        }
    }
}

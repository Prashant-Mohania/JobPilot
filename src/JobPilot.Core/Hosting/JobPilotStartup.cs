using System.Reflection;
using JobPilot.Access;
using JobPilot.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Hosting;

/// <summary>
/// Runs once at startup, in order: prepare storage, seed built-in roles, sync API keys from configuration,
/// register job groups declared with <see cref="JobGroupAttribute"/>, and log the setup state.
/// </summary>
internal sealed class JobPilotStartup : IHostedService
{
    private static readonly string[] AutoColors = { "#3b82f6", "#10b981", "#8b5cf6", "#f59e0b", "#ec4899", "#06b6d4", "#6366f1", "#84cc16" };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<JobPilotOptions> _options;
    private readonly SetupTokenProvider _setupToken;
    private readonly FunctionGroupIndex _groupIndex;
    private readonly ILogger<JobPilotStartup> _logger;

    public JobPilotStartup(IServiceScopeFactory scopeFactory, IOptions<JobPilotOptions> options, SetupTokenProvider setupToken,
        FunctionGroupIndex groupIndex, ILogger<JobPilotStartup> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _setupToken = setupToken;
        _groupIndex = groupIndex;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;

        var initializer = services.GetService<IJobPilotStorageInitializer>()
            ?? throw new InvalidOperationException("JobPilot has no storage. Call UseSqliteStorage, UseSqlServerStorage or UsePostgreSqlStorage when adding JobPilot.");
        await initializer.InitializeAsync(cancellationToken);

        await SeedRolesAsync(services.GetRequiredService<IRoleStore>(), cancellationToken);
        await SyncConfiguredKeysAsync(services.GetRequiredService<IApiKeyStore>(), services.GetRequiredService<IRoleStore>(), cancellationToken);
        await RegisterCodeGroupsAsync(services.GetRequiredService<IJobGroupStore>(), cancellationToken);
        _groupIndex.Invalidate();

        var users = services.GetRequiredService<IUserStore>();
        if (!await users.AnyAsync(cancellationToken))
        {
            var path = _options.Value.NormalizedRoutePath + "/setup";
            if (_options.Value.Authentication.RequireSetupToken)
            {
                _logger.LogWarning("JobPilot has no users yet. Open {Path} to create the first admin. Setup token: {Token}", path, _setupToken.Token);
            }
            else
            {
                _logger.LogWarning("JobPilot has no users yet. Open {Path} to create the first admin.", path);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedRolesAsync(IRoleStore roles, CancellationToken cancellationToken)
    {
        var existing = (await roles.ListAsync(cancellationToken)).ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var role in BuiltInRoles.Create())
        {
            if (existing.TryGetValue(role.Id, out var current))
            {
                // Built-in roles are fixed; restore them if the stored copy drifted.
                current.Name = role.Name;
                current.Description = role.Description;
                current.IsBuiltIn = true;
                current.Rules = role.Rules;
                current.CanControlHost = role.CanControlHost;
                current.CanManageAccess = role.CanManageAccess;
                await roles.UpdateAsync(current, cancellationToken);
            }
            else
            {
                await roles.AddAsync(role, cancellationToken);
            }
        }
    }

    private async Task SyncConfiguredKeysAsync(IApiKeyStore keys, IRoleStore roles, CancellationToken cancellationToken)
    {
        var configured = _options.Value.Authentication.ApiKeys.Where(k => !string.IsNullOrWhiteSpace(k.Key)).ToList();
        var stored = (await keys.ListAsync(cancellationToken)).Where(k => k.FromConfig).ToList();
        var allRoles = await roles.ListAsync(cancellationToken);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in configured)
        {
            if (entry.Key.Length < 24)
            {
                _logger.LogError("Configured API key {Name} is shorter than 24 characters and was ignored.", entry.Name);
                continue;
            }

            var role = allRoles.FirstOrDefault(r => string.Equals(r.Id, entry.Role, StringComparison.OrdinalIgnoreCase) ||
                                                    string.Equals(r.Name, entry.Role, StringComparison.OrdinalIgnoreCase));
            if (role is null || role.CanManageAccess)
            {
                _logger.LogError("Configured API key {Name} uses role {Role}, which doesn't exist or manages access. The key was ignored.", entry.Name, entry.Role);
                continue;
            }

            var hash = ApiKeyHasher.Hash(entry.Key);
            seen.Add(hash);
            var key = stored.FirstOrDefault(k => k.Hash == hash);
            var isNew = key is null;
            key ??= new ApiKey { Hash = hash, FromConfig = true, CreatedBy = "appsettings.json" };
            key.Name = string.IsNullOrWhiteSpace(entry.Name) ? "Configured key" : entry.Name;
            key.Prefix = ApiKeyHasher.PrefixOf(entry.Key);
            key.RoleId = role.Id;
            key.AllGroups = entry.JobGroups.Count == 0;
            key.GroupIds = entry.JobGroups.ToList();
            key.RevokedAt = null;
            if (isNew) await keys.AddAsync(key, cancellationToken);
            else await keys.UpdateAsync(key, cancellationToken);
        }

        foreach (var removed in stored.Where(k => !seen.Contains(k.Hash)))
        {
            await keys.DeleteAsync(removed.Id, cancellationToken);
        }
    }

    private async Task RegisterCodeGroupsAsync(IJobGroupStore store, CancellationToken cancellationToken)
    {
        var declared = ScanJobGroups();
        var existing = (await store.ListAsync(cancellationToken)).ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        var colorIndex = existing.Count;

        foreach (var (id, (name, functions)) in declared)
        {
            if (existing.TryGetValue(id, out var group))
            {
                group.CodeFunctions = functions; // names, colours and descriptions edited in the dashboard are kept
                group.ManualFunctions = group.ManualFunctions.Where(f => !functions.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
                group.IsCodeDefined = true;
            }
            else
            {
                group = new JobGroup
                {
                    Id = id,
                    Name = name,
                    Color = AutoColors[colorIndex++ % AutoColors.Length],
                    CodeFunctions = functions,
                    IsCodeDefined = true
                };
                _logger.LogInformation("Registered job group {Group} from code with {Count} function(s).", id, functions.Count);
            }

            await store.SaveAsync(group, cancellationToken);
        }

        foreach (var stale in existing.Values.Where(g => g.IsCodeDefined && !declared.ContainsKey(g.Id)))
        {
            stale.IsCodeDefined = false;
            stale.CodeFunctions = new List<string>();
            await store.SaveAsync(stale, cancellationToken);
        }
    }

    /// <summary>Finds <see cref="JobGroupAttribute"/> on methods and their classes, keyed by the scheduler's function name.</summary>
    internal static Dictionary<string, (string Name, List<string> Functions)> ScanJobGroups(IEnumerable<Assembly>? assemblies = null)
    {
        var result = new Dictionary<string, (string Name, List<string> Functions)>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies ?? AppDomain.CurrentDomain.GetAssemblies())
        {
            var assemblyName = assembly.GetName().Name ?? string.Empty;
            if (assembly.IsDynamic || assemblyName.StartsWith("System", StringComparison.Ordinal) ||
                assemblyName.StartsWith("Microsoft", StringComparison.Ordinal) || assemblyName.StartsWith("netstandard", StringComparison.Ordinal))
            {
                continue;
            }

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).ToArray()!;
            }

            foreach (var type in types)
            {
                var classGroups = type.GetCustomAttributes<JobGroupAttribute>(inherit: true).ToList();
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    var groups = classGroups.Concat(method.GetCustomAttributes<JobGroupAttribute>(inherit: true)).ToList();
                    if (groups.Count == 0)
                    {
                        continue;
                    }

                    var function = GetFunctionName(method);
                    if (function is null)
                    {
                        continue;
                    }

                    foreach (var group in groups.Where(g => !string.IsNullOrWhiteSpace(g.Id)))
                    {
                        if (!result.TryGetValue(group.Id, out var entry))
                        {
                            entry = (group.Name ?? group.Id, new List<string>());
                            result[group.Id] = entry;
                        }

                        if (!entry.Functions.Contains(function, StringComparer.OrdinalIgnoreCase))
                        {
                            entry.Functions.Add(function);
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Reads the function name from a scheduler attribute such as <c>[TickerFunction("Name")]</c> (first string constructor argument).</summary>
    private static string? GetFunctionName(MethodInfo method)
    {
        foreach (var data in method.GetCustomAttributesData())
        {
            var name = data.AttributeType.Name;
            if (!name.EndsWith("FunctionAttribute", StringComparison.Ordinal) && !name.EndsWith("JobAttribute", StringComparison.Ordinal))
            {
                continue;
            }

            var arg = data.ConstructorArguments.FirstOrDefault(a => a.ArgumentType == typeof(string));
            if (arg.Value is string value && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;
using JobPilot.Core.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JobPilot.Core.Services;

/// <summary>
/// Scans assemblies at startup for [JobGroup] attributes on methods and auto-registers
/// job groups into IJobGroupStore. Existing groups (user-modified via UI) are NEVER overwritten.
/// Only new groups are created. Function-to-group mappings from code are always refreshed.
/// </summary>
public class JobGroupAutoRegistrationService : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<JobGroupAutoRegistrationService> _logger;

    // Color palette for auto-registered groups
    private static readonly string[] _autoColors = { "#3b82f6", "#10b981", "#8b5cf6", "#f59e0b", "#ef4444", "#ec4899", "#06b6d4", "#6366f1" };

    public JobGroupAutoRegistrationService(IServiceScopeFactory scopeFactory, ILogger<JobGroupAutoRegistrationService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var groupStore = scope.ServiceProvider.GetService<IJobGroupStore>();
            if (groupStore == null)
            {
                _logger.LogDebug("No IJobGroupStore registered, skipping JobGroup auto-registration.");
                return;
            }

            // Scan all loaded assemblies for methods with [JobGroup] attribute
            var codeDefinedGroups = ScanForJobGroupAttributes();

            if (codeDefinedGroups.Count == 0)
            {
                _logger.LogDebug("No [JobGroup] attributes found in assemblies.");
                return;
            }

            var existingGroups = await groupStore.GetAllJobGroupsAsync(cancellationToken);
            var existingById = existingGroups.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
            var colorIndex = 0;

            foreach (var (groupId, info) in codeDefinedGroups)
            {
                if (existingById.TryGetValue(groupId, out var existing))
                {
                    // Group already exists in store (user may have changed name/color/description via UI)
                    // DO NOT overwrite user changes. Only update the Functions list from code.
                    var codeDefinedFunctions = info.Functions;
                    var mergedFunctions = existing.Functions?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var fn in codeDefinedFunctions)
                    {
                        mergedFunctions.Add(fn);
                    }
                    existing.Functions = mergedFunctions.ToList();
                    existing.IsCodeDefined = true;
                    await groupStore.SaveJobGroupAsync(existing, cancellationToken);

                    _logger.LogInformation("JobGroup '{GroupId}' already exists - merged {Count} code-defined function(s), preserved user changes.",
                        groupId, codeDefinedFunctions.Count);
                }
                else
                {
                    // New group from code - create it
                    var newGroup = new JobGroupInfo
                    {
                        Id = groupId,
                        Name = info.Name,
                        Description = $"Auto-registered from [JobGroup] attribute in code",
                        ColorHex = _autoColors[colorIndex % _autoColors.Length],
                        Functions = info.Functions,
                        IsCodeDefined = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    await groupStore.SaveJobGroupAsync(newGroup, cancellationToken);
                    colorIndex++;

                    _logger.LogInformation("Auto-registered new JobGroup '{GroupId}' ('{GroupName}') with {Count} function(s).",
                        groupId, info.Name, info.Functions.Count);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error during JobGroup auto-registration scan. Dashboard will still work.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Scans all loaded assemblies for methods decorated with [JobGroup].
    /// Returns a dictionary keyed by JobGroupId → (Name, list of function names).
    /// </summary>
    private Dictionary<string, (string Name, List<string> Functions)> ScanForJobGroupAttributes()
    {
        var result = new Dictionary<string, (string Name, List<string> Functions)>(StringComparer.OrdinalIgnoreCase);

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            // Skip system/framework assemblies
            var assemblyName = assembly.GetName().Name ?? string.Empty;
            if (assemblyName.StartsWith("System", StringComparison.OrdinalIgnoreCase) ||
                assemblyName.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                assemblyName.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                foreach (var type in assembly.GetTypes())
                {
                    // Check class-level [JobGroup] attributes
                    var classGroupAttrs = type.GetCustomAttributes<JobGroupAttribute>(inherit: true).ToList();

                    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        // Get all [JobGroup] attributes on the method (AllowMultiple = true)
                        var methodGroupAttrs = method.GetCustomAttributes<JobGroupAttribute>(inherit: true).ToList();

                        // Merge class-level + method-level attributes
                        var allAttrs = classGroupAttrs.Concat(methodGroupAttrs).ToList();
                        if (allAttrs.Count == 0) continue;

                        // Try to find the function name from TickerQ's [TickerFunction] attribute
                        var functionName = GetTickerFunctionName(method) ?? $"{type.Name}.{method.Name}";

                        foreach (var attr in allAttrs)
                        {
                            if (string.IsNullOrWhiteSpace(attr.JobGroupId)) continue;

                            if (!result.TryGetValue(attr.JobGroupId, out var entry))
                            {
                                entry = (attr.JobGroupName ?? attr.JobGroupId, new List<string>());
                                result[attr.JobGroupId] = entry;
                            }

                            if (!entry.Functions.Contains(functionName, StringComparer.OrdinalIgnoreCase))
                            {
                                entry.Functions.Add(functionName);
                            }
                        }
                    }
                }
            }
            catch (ReflectionTypeLoadException)
            {
                // Some assemblies may not be loadable - skip
            }
            catch (Exception)
            {
                // Skip problematic assemblies
            }
        }

        return result;
    }

    /// <summary>
    /// Tries to read the function name from TickerQ's [TickerFunction("name")] attribute.
    /// </summary>
    private static string? GetTickerFunctionName(MethodInfo method)
    {
        // Look for TickerFunction attribute by name (avoid direct dependency on TickerQ)
        var tickerAttr = method.GetCustomAttributes(inherit: true)
            .FirstOrDefault(a => a.GetType().Name == "TickerFunctionAttribute");

        if (tickerAttr == null) return null;

        // Read the Name property via reflection
        var nameProp = tickerAttr.GetType().GetProperty("Name") ??
                       tickerAttr.GetType().GetProperty("FunctionName");

        if (nameProp != null)
        {
            return nameProp.GetValue(tickerAttr)?.ToString();
        }

        // Try constructor argument (first string parameter)
        var ctorArgs = tickerAttr.GetType()
            .GetConstructors()
            .SelectMany(c => c.GetParameters())
            .ToList();

        // Fallback: try the first string field
        var fields = tickerAttr.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
        foreach (var field in fields)
        {
            if (field.FieldType == typeof(string))
            {
                var val = field.GetValue(tickerAttr)?.ToString();
                if (!string.IsNullOrWhiteSpace(val)) return val;
            }
        }

        return null;
    }
}

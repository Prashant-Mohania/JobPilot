using System.Reflection;

namespace JobPilot.Jobs;

/// <summary>A class or method marked with <see cref="JobFunctionAttribute"/>.</summary>
/// <param name="Method">The marked method, or null when the class itself is marked.</param>
public sealed record DeclaredJobFunction(string Name, Type Type, MethodInfo? Method, string? ExampleArguments);

/// <summary>Finds functions declared with <see cref="JobFunctionAttribute"/> in the loaded assemblies.</summary>
public static class JobFunctionCatalog
{
    public static IReadOnlyList<DeclaredJobFunction> Scan(IEnumerable<Assembly>? assemblies = null)
    {
        var result = new List<DeclaredJobFunction>();
        foreach (var type in GetTypes(assemblies))
        {
            if (type.GetCustomAttribute<JobFunctionAttribute>(inherit: false) is { } onClass)
            {
                result.Add(new DeclaredJobFunction(onClass.Name, type, null, onClass.ExampleArguments));
            }

            foreach (var method in GetMethods(type))
            {
                if (method.GetCustomAttribute<JobFunctionAttribute>(inherit: false) is { } onMethod)
                {
                    result.Add(new DeclaredJobFunction(onMethod.Name, type, method, onMethod.ExampleArguments));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Indexes functions by name. Two functions with one name would share permissions, so that is an error.
    /// </summary>
    public static Dictionary<string, DeclaredJobFunction> ByName(IEnumerable<DeclaredJobFunction> functions)
    {
        var result = new Dictionary<string, DeclaredJobFunction>(StringComparer.OrdinalIgnoreCase);
        foreach (var function in functions)
        {
            if (!result.TryAdd(function.Name, function))
            {
                throw new InvalidOperationException(
                    $"[JobFunction(\"{function.Name}\")] is used on both {result[function.Name].Type.FullName} and {function.Type.FullName}. Give each function its own name.");
            }
        }

        return result;
    }

    internal static IEnumerable<Type> GetTypes(IEnumerable<Assembly>? assemblies)
    {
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
                yield return type;
            }
        }
    }

    internal static MethodInfo[] GetMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
}

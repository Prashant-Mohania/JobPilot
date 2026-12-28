using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;

namespace JobPilot.Hangfire;

/// <summary>Converts a job method's arguments to and from a JSON object keyed by parameter name.</summary>
internal static class HangfireArguments
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
        Converters = { new JsonStringEnumConverter() }
    };

    public static object?[] Parse(MethodInfo method, string? json)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(json))
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JobPilotValidationException("Write the arguments as a JSON object with one entry per parameter, for example {\"customerId\": \"42\"}.");
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                values[property.Name] = property.Value.Clone();
            }
        }

        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (IsSupplied(parameter.ParameterType))
            {
                arguments[i] = parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
            }
            else if (values.Remove(parameter.Name!, out var value))
            {
                try
                {
                    arguments[i] = value.Deserialize(parameter.ParameterType, Json);
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException)
                {
                    throw new JobPilotValidationException($"'{parameter.Name}' isn't a valid {parameter.ParameterType.Name}: {ex.Message}", ex);
                }
            }
            else if (parameter.HasDefaultValue)
            {
                arguments[i] = parameter.DefaultValue;
            }
            else
            {
                throw new JobPilotValidationException($"This job needs a value for '{parameter.Name}' ({parameter.ParameterType.Name}).");
            }
        }

        return values.Count == 0
            ? arguments
            : throw new JobPilotValidationException($"This job has no parameter named {string.Join(", ", values.Keys.Select(k => $"'{k}'"))}.");
    }

    public static string? Format(Job? job)
    {
        if (job is null)
        {
            return null;
        }

        var result = new JsonObject();
        var parameters = job.Method.GetParameters();
        for (var i = 0; i < parameters.Length && i < job.Args.Count; i++)
        {
            if (IsSupplied(parameters[i].ParameterType))
            {
                continue;
            }

            try
            {
                result[parameters[i].Name!] = JsonSerializer.SerializeToNode(job.Args[i], parameters[i].ParameterType, Json);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                result[parameters[i].Name!] = $"<{parameters[i].ParameterType.Name}, can't be shown as JSON>";
            }
        }

        return result.Count == 0 ? null : result.ToJsonString();
    }

    /// <summary>A starting point for the job form: every parameter with an empty value.</summary>
    public static string? Example(MethodInfo method)
    {
        var result = new JsonObject();
        foreach (var parameter in method.GetParameters().Where(p => !IsSupplied(p.ParameterType)))
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            result[parameter.Name!] = parameter.HasDefaultValue ? JsonSerializer.SerializeToNode(parameter.DefaultValue, Json)
                : type == typeof(string) ? string.Empty
                : type.IsPrimitive || type.IsEnum || type == typeof(decimal) || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset)
                    ? JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type, Json)
                : typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? new JsonArray()
                : new JsonObject();
        }

        return result.Count == 0 ? null : result.ToJsonString();
    }

    /// <summary>Parameters Hangfire fills in itself when the job runs.</summary>
    private static bool IsSupplied(Type type) =>
        type == typeof(CancellationToken) || type == typeof(PerformContext) || type == typeof(IJobCancellationToken);
}

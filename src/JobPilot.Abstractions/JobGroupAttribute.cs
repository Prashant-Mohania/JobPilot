namespace JobPilot;

/// <summary>
/// Puts a job function into a JobPilot job group. Groups organise the dashboard and scope what users can see.
/// Apply it next to the attribute that names the function: OpenTicker's <c>[TickerFunction]</c>, or
/// <see cref="JobFunctionAttribute"/> for Quartz.NET and Hangfire. Can be repeated.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true, AllowMultiple = true)]
public sealed class JobGroupAttribute : Attribute
{
    public JobGroupAttribute(string id, string? name = null)
    {
        Id = id;
        Name = name;
    }

    /// <summary>Stable identifier, for example <c>grp_finance</c>.</summary>
    public string Id { get; }

    /// <summary>Display name used when the group is first created. Later edits in the dashboard are kept.</summary>
    public string? Name { get; }
}

namespace JobPilot;

/// <summary>
/// Names a job for JobPilot when the scheduler has no naming attribute of its own.
/// Put it on a Quartz.NET <c>IJob</c> class, or on the method a Hangfire job calls. JobPilot shows the name, uses it in
/// role rules and job groups, and lets people with permission start the job from the dashboard.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class JobFunctionAttribute : Attribute
{
    public JobFunctionAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Unique name, for example <c>Invoice.Generate</c>.</summary>
    public string Name { get; }

    /// <summary>Optional sample arguments, as JSON, offered in the dashboard's job form.</summary>
    public string? ExampleArguments { get; set; }
}

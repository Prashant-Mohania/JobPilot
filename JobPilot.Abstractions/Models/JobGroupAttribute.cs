using System;

namespace JobPilot.Abstractions.Models;

/// <summary>
/// Optional attribute allowing developers to assign a default Job Group to a background function directly in C# code.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true, AllowMultiple = true)]
public class JobGroupAttribute : Attribute
{
    public string JobGroupId { get; }
    public string? JobGroupName { get; }

    public JobGroupAttribute(string jobGroupId, string? jobGroupName = null)
    {
        JobGroupId = jobGroupId;
        JobGroupName = jobGroupName;
    }
}

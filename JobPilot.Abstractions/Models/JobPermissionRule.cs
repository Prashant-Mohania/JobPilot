using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class JobPermissionRule
{
    /// <summary>
    /// Function name pattern (e.g., "Payment.*", "CleanupJob", "*")
    /// </summary>
    public string FunctionPattern { get; set; } = "*";

    /// <summary>
    /// Existing enterprise user roles allowed for this function (e.g. "FinanceManager", "DevOps")
    /// </summary>
    public List<string> AllowedRoles { get; set; } = new();

    /// <summary>
    /// Minimum JobPilot role required to perform actions on this function
    /// </summary>
    public JobPilotUserRole RequiredRole { get; set; } = JobPilotUserRole.Operator;

    /// <summary>
    /// Specific actions allowed (if empty, all actions allowed for RequiredRole)
    /// </summary>
    public List<JobPilotAction> AllowedActions { get; set; } = new();
}

public class JobPilotApiKey
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public JobPilotUserRole Role { get; set; } = JobPilotUserRole.Operator;
    public List<string> AllowedFunctions { get; set; } = new() { "*" };
    public List<string> AllowedJobGroupIds { get; set; } = new() { "*" };
}

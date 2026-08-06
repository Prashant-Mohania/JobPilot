using System;
using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class JobPilotRoleDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty; // e.g., "FinanceTeam", "DevOpsAdmins", "Auditors"
    public string Description { get; set; } = string.Empty;
    public bool IsSystemRole { get; set; }
    public List<string> AllowedJobGroupIds { get; set; } = new() { "*" };
    public List<JobResourcePermissionRule> ResourcePermissions { get; set; } = new();
}

public class JobResourcePermissionRule
{
    public string ResourcePattern { get; set; } = "*"; // e.g. "Payment.*", "OrderJob", "*"
    public List<JobPilotAction> AllowedActions { get; set; } = new();
}

public class JobPilotUserRoleAssignment
{
    public string UserPrincipalName { get; set; } = string.Empty; // e.g., "user@company.com" or Entra ID / SSO Email
    public List<string> AssignedRoleIds { get; set; } = new();
}

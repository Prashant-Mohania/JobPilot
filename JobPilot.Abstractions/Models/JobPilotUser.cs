using System;
using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class JobPilotUser
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string RoleId { get; set; } = "role_admin";
    public string RoleName { get; set; } = "Administrator";
    public JobPilotUserRole Role { get; set; } = JobPilotUserRole.Admin;
    public List<string> AllowedFunctions { get; set; } = new() { "*" };
    public List<string> AllowedJobGroupIds { get; set; } = new() { "*" };
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public bool IsDisabled { get; set; }
    public bool IsPortalAccessEnabled { get; set; } = true;
}

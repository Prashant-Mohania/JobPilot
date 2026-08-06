using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using JobPilot.Abstractions.Models;
using JobPilot.Core.Configuration;
using Microsoft.Extensions.Options;

namespace JobPilot.Core.Security;

public class JobPilotRbacEvaluator
{
    private readonly JobPilotOptions _options;

    public JobPilotRbacEvaluator(IOptions<JobPilotOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>
    /// Resolves the user's highest JobPilotUserRole from their ClaimsPrincipal.
    /// If Authentication Mode is None, returns Admin.
    /// </summary>
    public JobPilotUserRole GetUserRole(ClaimsPrincipal? user)
    {
        if (_options.Authentication.Mode == JobPilotAuthenticationMode.None)
        {
            return JobPilotUserRole.Admin;
        }

        if (user == null || user.Identity?.IsAuthenticated != true)
        {
            return JobPilotUserRole.Viewer;
        }

        var highestRole = JobPilotUserRole.Viewer;

        // Check standard Role claims
        var userRoles = user.Claims
            .Where(c => c.Type == ClaimTypes.Role || c.Type == "role" || c.Type == "roles" || c.Type == "groups")
            .Select(c => c.Value)
            .ToList();

        var mappings = _options.Authentication.Rbac.RoleMappings;

        foreach (var role in userRoles)
        {
            if (mappings.TryGetValue(role, out var mappedRole))
            {
                if (mappedRole > highestRole)
                {
                    highestRole = mappedRole;
                }
            }
        }

        // If user has 'Admin' claim or is Administrator, upgrade
        if (userRoles.Any(r => string.Equals(r, "Administrator", StringComparison.OrdinalIgnoreCase) || string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
        {
            return JobPilotUserRole.Admin;
        }

        return highestRole;
    }

    /// <summary>
    /// Evaluates if the user is permitted to perform the action on a specific function name.
    /// Supports per-job function rules and role hierarchy.
    public bool CanUserAccessJobGroup(ClaimsPrincipal? user, string? jobGroupId)
    {
        var role = GetUserRole(user);
        if (role == JobPilotUserRole.Admin) return true;
        if (string.IsNullOrEmpty(jobGroupId) || jobGroupId == "grp_default") return true;

        var allowedGroups = user?.Claims
            .Where(c => c.Type == "AllowedJobGroup" || c.Type == "job_group")
            .Select(c => c.Value)
            .ToList() ?? new List<string>();

        if (!allowedGroups.Any() || allowedGroups.Contains("*")) return true;
        return allowedGroups.Contains(jobGroupId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Evaluates if the user is permitted to perform the action on a specific function name.
    /// Supports per-job function rules and role hierarchy.
    /// </summary>
    public bool CanPerformAction(ClaimsPrincipal? user, string? functionName, JobPilotAction action)
    {
        var role = GetUserRole(user);

        // Admins can do anything
        if (role == JobPilotUserRole.Admin)
        {
            return true;
        }

        // Host Control requires Manager or Admin
        if (action == JobPilotAction.ControlHost)
        {
            return role >= JobPilotUserRole.Manager;
        }

        // Delete requires Manager or Admin
        if (action == JobPilotAction.Delete)
        {
            return role >= JobPilotUserRole.Manager;
        }

        // View is allowed for all authenticated/viewer roles
        if (action == JobPilotAction.View)
        {
            return true;
        }

        // Check per-job / function rules if specified
        if (!string.IsNullOrEmpty(functionName) && _options.Authentication.Rbac.JobRules.Any())
        {
            var matchingRules = _options.Authentication.Rbac.JobRules
                .Where(r => IsPatternMatch(functionName, r.FunctionPattern))
                .ToList();

            foreach (var rule in matchingRules)
            {
                // Check if user has required enterprise role for this job
                if (rule.AllowedRoles.Any())
                {
                    var userClaims = user?.Claims
                        .Where(c => c.Type == ClaimTypes.Role || c.Type == "role" || c.Type == "roles" || c.Type == "groups")
                        .Select(c => c.Value)
                        .ToList() ?? new List<string>();

                    var hasRole = rule.AllowedRoles.Any(ar => userClaims.Any(uc => string.Equals(uc, ar, StringComparison.OrdinalIgnoreCase)));
                    if (!hasRole)
                    {
                        return false;
                    }
                }

                if (role < rule.RequiredRole)
                {
                    return false;
                }

                if (rule.AllowedActions.Any() && !rule.AllowedActions.Contains(action))
                {
                    return false;
                }
            }
        }

        // Default role checks for Operator / Manager
        return action switch
        {
            JobPilotAction.Trigger => role >= JobPilotUserRole.Operator,
            JobPilotAction.PauseToggle => role >= JobPilotUserRole.Operator,
            JobPilotAction.CancelStop => role >= JobPilotUserRole.Operator,
            JobPilotAction.CreateEdit => role >= JobPilotUserRole.Manager,
            _ => false
        };
    }

    private static bool IsPatternMatch(string input, string pattern)
    {
        if (pattern == "*") return true;
        var regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(input, regexPattern, RegexOptions.IgnoreCase);
    }
}

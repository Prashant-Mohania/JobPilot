using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DefaultJobPilotRoleStore : IJobPilotRoleStore
{
    private static readonly SemaphoreSlim _lock = new(1, 1);
    private readonly string _filePath;
    private RoleStoreData _data = new();
    private bool _initialized;

    private sealed record RoleStoreData
    {
        public List<JobPilotRoleDefinition> Roles { get; set; } = new();
        public List<JobPilotUserRoleAssignment> UserAssignments { get; set; } = new();
    }

    public DefaultJobPilotRoleStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "JobPilot");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "jobpilot_roles.json");
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized) return;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;

            if (File.Exists(_filePath))
            {
                var json = await File.ReadAllTextAsync(_filePath, cancellationToken);
                _data = JsonSerializer.Deserialize<RoleStoreData>(json) ?? new RoleStoreData();
            }

            _initialized = true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task SaveToFileAsync(CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }

    public async Task<List<JobPilotRoleDefinition>> GetAllRolesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _data.Roles.ToList();
    }

    public async Task<JobPilotRoleDefinition?> GetRoleByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _data.Roles.FirstOrDefault(r => r.Id == id);
    }

    public async Task SaveRoleAsync(JobPilotRoleDefinition role, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var existing = _data.Roles.FirstOrDefault(r => r.Id == role.Id || string.Equals(r.Name, role.Name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Name = role.Name;
            existing.Description = role.Description;
            existing.ResourcePermissions = role.ResourcePermissions;
        }
        else
        {
            if (string.IsNullOrEmpty(role.Id)) role.Id = Guid.NewGuid().ToString();
            _data.Roles.Add(role);
        }
        await SaveToFileAsync(cancellationToken);
    }

    public async Task DeleteRoleAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        _data.Roles.RemoveAll(r => r.Id == id && !r.IsSystemRole);
        await SaveToFileAsync(cancellationToken);
    }

    public async Task<List<JobPilotUserRoleAssignment>> GetAllUserAssignmentsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _data.UserAssignments.ToList();
    }

    public async Task<JobPilotUserRoleAssignment?> GetUserAssignmentAsync(string userPrincipalName, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _data.UserAssignments.FirstOrDefault(u => string.Equals(u.UserPrincipalName, userPrincipalName, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AssignUserRolesAsync(string userPrincipalName, List<string> roleIds, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var assignment = _data.UserAssignments.FirstOrDefault(u => string.Equals(u.UserPrincipalName, userPrincipalName, StringComparison.OrdinalIgnoreCase));
        if (assignment != null)
        {
            assignment.AssignedRoleIds = roleIds ?? new List<string>();
        }
        else
        {
            _data.UserAssignments.Add(new JobPilotUserRoleAssignment
            {
                UserPrincipalName = userPrincipalName,
                AssignedRoleIds = roleIds ?? new List<string>()
            });
        }
        await SaveToFileAsync(cancellationToken);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DbJobPilotRoleStore : IJobPilotRoleStore
{
    private readonly JobPilotDbContext _context;

    public DbJobPilotRoleStore(JobPilotDbContext context)
    {
        _context = context;
    }

    public async Task<List<JobPilotRoleDefinition>> GetAllRolesAsync(CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        return await _context.Roles.ToListAsync(cancellationToken);
    }

    public async Task<JobPilotRoleDefinition?> GetRoleByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        return await _context.Roles.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task SaveRoleAsync(JobPilotRoleDefinition role, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        var existing = await _context.Roles.FirstOrDefaultAsync(r => r.Id == role.Id || string.Equals(r.Name, role.Name), cancellationToken);
        if (existing != null)
        {
            existing.Name = role.Name;
            existing.Description = role.Description;
            existing.IsSystemRole = role.IsSystemRole;
            existing.AllowedJobGroupIds = role.AllowedJobGroupIds;
            existing.ResourcePermissions = role.ResourcePermissions;
            _context.Roles.Update(existing);
        }
        else
        {
            if (string.IsNullOrEmpty(role.Id)) role.Id = Guid.NewGuid().ToString();
            _context.Roles.Add(role);
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteRoleAsync(string id, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        var role = await _context.Roles.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role != null && !role.IsSystemRole)
        {
            _context.Roles.Remove(role);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<List<JobPilotUserRoleAssignment>> GetAllUserAssignmentsAsync(CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.UserAssignments.ToListAsync(cancellationToken);
    }

    public async Task<JobPilotUserRoleAssignment?> GetUserAssignmentAsync(string userPrincipalName, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.UserAssignments.FirstOrDefaultAsync(a => a.UserPrincipalName == userPrincipalName, cancellationToken);
    }

    public async Task AssignUserRolesAsync(string userPrincipalName, List<string> roleIds, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        var existing = await _context.UserAssignments.FirstOrDefaultAsync(a => a.UserPrincipalName == userPrincipalName, cancellationToken);
        if (existing != null)
        {
            existing.AssignedRoleIds = roleIds;
            _context.UserAssignments.Update(existing);
        }
        else
        {
            _context.UserAssignments.Add(new JobPilotUserRoleAssignment
            {
                UserPrincipalName = userPrincipalName,
                AssignedRoleIds = roleIds
            });
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    private void EnsureSeeded()
    {
        _context.Database.EnsureCreated();
    }
}

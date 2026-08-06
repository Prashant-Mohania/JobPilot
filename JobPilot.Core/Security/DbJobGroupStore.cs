using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DbJobGroupStore : IJobGroupStore
{
    private readonly JobPilotDbContext _context;

    public DbJobGroupStore(JobPilotDbContext context)
    {
        _context = context;
    }

    public async Task<List<JobGroupInfo>> GetAllJobGroupsAsync(CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.JobGroups.ToListAsync(cancellationToken);
    }

    public async Task<JobGroupInfo?> GetJobGroupByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.JobGroups.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
    }

    public async Task SaveJobGroupAsync(JobGroupInfo group, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        var existing = await _context.JobGroups.FirstOrDefaultAsync(g => g.Id == group.Id || string.Equals(g.Name, group.Name, StringComparison.OrdinalIgnoreCase), cancellationToken);
        if (existing != null)
        {
            existing.Name = group.Name;
            existing.Description = group.Description;
            existing.ColorHex = group.ColorHex;
            existing.Functions = group.Functions;
            _context.JobGroups.Update(existing);
        }
        else
        {
            if (string.IsNullOrEmpty(group.Id)) group.Id = Guid.NewGuid().ToString();
            _context.JobGroups.Add(group);
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteJobGroupAsync(string id, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        var group = await _context.JobGroups.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group != null)
        {
            _context.JobGroups.Remove(group);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}

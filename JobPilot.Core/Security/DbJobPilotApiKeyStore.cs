using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DbJobPilotApiKeyStore : IJobPilotApiKeyStore
{
    private readonly JobPilotDbContext _context;

    public DbJobPilotApiKeyStore(JobPilotDbContext context)
    {
        _context = context;
    }

    public async Task<List<JobPilotApiKey>> GetAllApiKeysAsync(CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.ApiKeys.ToListAsync(cancellationToken);
    }

    public async Task<JobPilotApiKey?> GetApiKeyByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        return await _context.ApiKeys.FirstOrDefaultAsync(k => string.Equals(k.Key, key), cancellationToken);
    }

    public async Task CreateApiKeyAsync(JobPilotApiKey key, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        if (string.IsNullOrWhiteSpace(key.Key))
        {
            key.Key = $"jp_cli_{Guid.NewGuid():N}";
        }
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokeApiKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        _context.Database.EnsureCreated();
        var apiKey = await _context.ApiKeys.FirstOrDefaultAsync(k => string.Equals(k.Key, key), cancellationToken);
        if (apiKey != null)
        {
            _context.ApiKeys.Remove(apiKey);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}

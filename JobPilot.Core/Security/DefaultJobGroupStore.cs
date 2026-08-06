using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DefaultJobGroupStore : IJobGroupStore
{
    private static readonly SemaphoreSlim _lock = new(1, 1);
    private readonly string _filePath;
    private List<JobGroupInfo> _groups = new();
    private bool _initialized;

    public DefaultJobGroupStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "JobPilot");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "jobpilot_job_groups.json");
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
                _groups = JsonSerializer.Deserialize<List<JobGroupInfo>>(json) ?? new List<JobGroupInfo>();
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
        var json = JsonSerializer.Serialize(_groups, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }

    public async Task<List<JobGroupInfo>> GetAllJobGroupsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _groups.ToList();
    }

    public async Task<JobGroupInfo?> GetJobGroupByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _groups.FirstOrDefault(g => g.Id == id);
    }

    public async Task SaveJobGroupAsync(JobGroupInfo group, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var existing = _groups.FirstOrDefault(g => g.Id == group.Id || string.Equals(g.Name, group.Name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Name = group.Name;
            existing.Description = group.Description;
            existing.ColorHex = group.ColorHex;
            existing.Functions = group.Functions;
        }
        else
        {
            if (string.IsNullOrEmpty(group.Id)) group.Id = Guid.NewGuid().ToString();
            _groups.Add(group);
        }
        await SaveToFileAsync(cancellationToken);
    }

    public async Task DeleteJobGroupAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        _groups.RemoveAll(g => g.Id == id);
        await SaveToFileAsync(cancellationToken);
    }
}

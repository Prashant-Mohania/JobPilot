using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DefaultJobPilotApiKeyStore : IJobPilotApiKeyStore
{
    private static readonly SemaphoreSlim _lock = new(1, 1);
    private readonly string _filePath;
    private List<JobPilotApiKey> _keys = new();
    private bool _initialized;

    public DefaultJobPilotApiKeyStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "JobPilot");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "jobpilot_apikeys.json");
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
                _keys = JsonSerializer.Deserialize<List<JobPilotApiKey>>(json) ?? new List<JobPilotApiKey>();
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
        var json = JsonSerializer.Serialize(_keys, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }

    public async Task<List<JobPilotApiKey>> GetAllApiKeysAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _keys.ToList();
    }

    public async Task<JobPilotApiKey?> GetApiKeyByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _keys.FirstOrDefault(k => string.Equals(k.Key, key));
    }

    public async Task CreateApiKeyAsync(JobPilotApiKey key, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(key.Key))
        {
            key.Key = $"jp_cli_{Guid.NewGuid():N}";
        }
        _keys.Add(key);
        await SaveToFileAsync(cancellationToken);
    }

    public async Task RevokeApiKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        _keys.RemoveAll(k => string.Equals(k.Key, key));
        await SaveToFileAsync(cancellationToken);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DefaultJobPilotUserStore : IJobPilotUserStore
{
    private static readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly string _filePath;
    private List<JobPilotUser> _users = new();
    private bool _initialized;

    public DefaultJobPilotUserStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "JobPilot");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "jobpilot_users.json");
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized) return;

        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;

            if (File.Exists(_filePath))
            {
                var json = await File.ReadAllTextAsync(_filePath, cancellationToken);
                _users = JsonSerializer.Deserialize<List<JobPilotUser>>(json) ?? new List<JobPilotUser>();
            }

            if (!_users.Any())
            {
                // Seed single admin user matching appsettings basic credentials
                var adminUser = new JobPilotUser
                {
                    Id = Guid.NewGuid().ToString(),
                    Username = "admin",
                    DisplayName = "Administrator",
                    Email = "admin@jobpilot.local",
                    Role = JobPilotUserRole.Admin,
                    AllowedFunctions = new List<string> { "*" },
                    PasswordHash = HashPassword("admin"),
                    CreatedAt = DateTime.UtcNow
                };

                _users.Add(adminUser);
                await SaveToFileAsync(cancellationToken);
            }

            _initialized = true;
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private async Task SaveToFileAsync(CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(_users, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }

    public async Task<List<JobPilotUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _users.ToList();
    }

    public async Task<JobPilotUser?> GetUserByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _users.FirstOrDefault(u => u.Id == id);
    }

    public async Task<JobPilotUser?> GetUserByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        return _users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<JobPilotUser?> ValidateUserAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var user = _users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase) && !u.IsDisabled);
        if (user != null && VerifyPassword(password, user.PasswordHash))
        {
            user.LastLoginAt = DateTime.UtcNow;
            await SaveToFileAsync(cancellationToken);
            return user;
        }
        return null;
    }

    public async Task CreateUserAsync(JobPilotUser user, string password, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        user.PasswordHash = HashPassword(password);
        _users.Add(user);
        await SaveToFileAsync(cancellationToken);
    }

    public async Task UpdateUserRoleAndPermissionsAsync(string userId, JobPilotUserRole newRole, List<string> allowedFunctions, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var user = _users.FirstOrDefault(u => u.Id == userId);
        if (user != null)
        {
            user.Role = newRole;
            user.AllowedFunctions = allowedFunctions ?? new List<string> { "*" };
            await SaveToFileAsync(cancellationToken);
        }
    }

    public async Task SaveUserPermissionsAsync(JobPilotUser updatedUser, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        var user = _users.FirstOrDefault(u => u.Id == updatedUser.Id || string.Equals(u.Username, updatedUser.Username, StringComparison.OrdinalIgnoreCase));
        if (user != null)
        {
            user.Role = updatedUser.Role;
            user.IsPortalAccessEnabled = updatedUser.IsPortalAccessEnabled;
            user.AllowedJobGroupIds = updatedUser.AllowedJobGroupIds ?? new List<string> { "*" };
            user.AllowedFunctions = updatedUser.AllowedFunctions ?? new List<string> { "*" };
        }
        else
        {
            _users.Add(updatedUser);
        }
        await SaveToFileAsync(cancellationToken);
    }

    public async Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        _users.RemoveAll(u => u.Id == userId);
        await SaveToFileAsync(cancellationToken);
    }

    private static string HashPassword(string password)
    {
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(password + "JobPilotSalt2026");
        var hash = sha.ComputeHash(bytes);
        return Convert.ToBase64String(hash);
    }

    private static bool VerifyPassword(string password, string storedHash)
    {
        return HashPassword(password) == storedHash;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;
using JobPilot.Core.Security;

namespace TickerQ.Sample.WebAdmin;

public class CompanyUserEntity
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class SampleCompanyUserStore : IJobPilotUserStore
{
    private static readonly List<CompanyUserEntity> _companyUsersDb = new()
    {
        new CompanyUserEntity { Id = 1, Username = "admin", DisplayName = "System Admin", Email = "admin@company.com", Password = "admin" },
        new CompanyUserEntity { Id = 2, Username = "john_trader", DisplayName = "John Trader", Email = "john@traders.com", Password = "password123" },
        new CompanyUserEntity { Id = 3, Username = "alice_finance", DisplayName = "Alice Finance", Email = "alice@finance.com", Password = "password123" },
        new CompanyUserEntity { Id = 4, Username = "bob_system", DisplayName = "Bob System Ops", Email = "bob@system.com", Password = "password123" }
    };

    private readonly DefaultJobPilotUserStore _permissionsStore = new();

    public async Task<List<JobPilotUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        var savedPermissions = await _permissionsStore.GetAllUsersAsync(cancellationToken);
        var permMap = savedPermissions.ToDictionary(p => p.Username, StringComparer.OrdinalIgnoreCase);

        var result = new List<JobPilotUser>();
        foreach (var u in _companyUsersDb)
        {
            permMap.TryGetValue(u.Username, out var perm);
            result.Add(new JobPilotUser
            {
                Id = u.Id.ToString(),
                Username = u.Username,
                DisplayName = u.DisplayName,
                Email = u.Email,
                IsPortalAccessEnabled = perm?.IsPortalAccessEnabled ?? true,
                RoleId = perm?.RoleId ?? (string.Equals(u.Username, "admin", StringComparison.OrdinalIgnoreCase) ? "role_admin" : "role_operator"),
                RoleName = perm?.RoleName ?? (string.Equals(u.Username, "admin", StringComparison.OrdinalIgnoreCase) ? "Administrator" : "Operator"),
                Role = perm?.Role ?? (string.Equals(u.Username, "admin", StringComparison.OrdinalIgnoreCase) ? JobPilotUserRole.Admin : JobPilotUserRole.Operator),
                AllowedJobGroupIds = perm?.AllowedJobGroupIds ?? new List<string> { "*" }
            });
        }

        return result;
    }

    public async Task<JobPilotUser?> GetUserByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        var users = await GetAllUsersAsync(cancellationToken);
        return users.FirstOrDefault(u => u.Id == id);
    }

    public async Task<JobPilotUser?> GetUserByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        var users = await GetAllUsersAsync(cancellationToken);
        return users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<JobPilotUser?> ValidateUserAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        var dbUser = _companyUsersDb.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase) && u.Password == password);
        if (dbUser == null) return Task.FromResult<JobPilotUser?>(null).Result;

        // Look up saved permissions (role, allowed groups) from the permissions store
        var allSaved = await _permissionsStore.GetAllUsersAsync(cancellationToken);
        var savedPerm = allSaved.FirstOrDefault(p => string.Equals(p.Username, username, StringComparison.OrdinalIgnoreCase));

        return new JobPilotUser
        {
            Id = dbUser.Id.ToString(),
            Username = dbUser.Username,
            DisplayName = dbUser.DisplayName,
            Email = dbUser.Email,
            IsPortalAccessEnabled = savedPerm?.IsPortalAccessEnabled ?? true,
            RoleId = savedPerm?.RoleId ?? (string.Equals(dbUser.Username, "admin", StringComparison.OrdinalIgnoreCase) ? "role_admin" : "role_operator"),
            RoleName = savedPerm?.RoleName ?? (string.Equals(dbUser.Username, "admin", StringComparison.OrdinalIgnoreCase) ? "Administrator" : "Operator"),
            Role = savedPerm?.Role ?? (string.Equals(dbUser.Username, "admin", StringComparison.OrdinalIgnoreCase) ? JobPilotUserRole.Admin : JobPilotUserRole.Operator),
            AllowedJobGroupIds = savedPerm?.AllowedJobGroupIds ?? new List<string> { "*" }
        };
    }

    public Task CreateUserAsync(JobPilotUser user, string password, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public async Task UpdateUserRoleAndPermissionsAsync(string userId, JobPilotUserRole newRole, List<string> allowedFunctions, CancellationToken cancellationToken = default)
    {
        var user = await GetUserByIdAsync(userId, cancellationToken);
        if (user != null)
        {
            user.Role = newRole;
            user.AllowedFunctions = allowedFunctions;
            await _permissionsStore.SaveUserPermissionsAsync(user, cancellationToken);
        }
    }

    public async Task SaveUserPermissionsAsync(JobPilotUser user, CancellationToken cancellationToken = default)
    {
        await _permissionsStore.SaveUserPermissionsAsync(user, cancellationToken);
    }

    public Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}

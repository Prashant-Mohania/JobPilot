using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class DbJobPilotUserStore : IJobPilotUserStore
{
    private readonly JobPilotDbContext _context;

    public DbJobPilotUserStore(JobPilotDbContext context)
    {
        _context = context;
    }

    public async Task<List<JobPilotUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        return await _context.Users.ToListAsync(cancellationToken);
    }

    public async Task<JobPilotUser?> GetUserByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        return await _context.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<JobPilotUser?> GetUserByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        return await _context.Users.FirstOrDefaultAsync(u => string.Equals(u.Username, username), cancellationToken);
    }

    public async Task<JobPilotUser?> ValidateUserAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        var user = await _context.Users.FirstOrDefaultAsync(u => string.Equals(u.Username, username) && !u.IsDisabled, cancellationToken);
        if (user != null && VerifyPassword(password, user.PasswordHash))
        {
            user.LastLoginAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return user;
        }
        return null;
    }

    public async Task CreateUserAsync(JobPilotUser user, string password, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        user.PasswordHash = HashPassword(password);
        _context.Users.Add(user);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateUserRoleAndPermissionsAsync(string userId, JobPilotUserRole newRole, List<string> allowedFunctions, CancellationToken cancellationToken = default)
    {
        var user = await GetUserByIdAsync(userId, cancellationToken);
        if (user != null)
        {
            user.Role = newRole;
            user.AllowedFunctions = allowedFunctions ?? new List<string> { "*" };
            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task SaveUserPermissionsAsync(JobPilotUser updatedUser, CancellationToken cancellationToken = default)
    {
        EnsureSeeded();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == updatedUser.Id || string.Equals(u.Username, updatedUser.Username), cancellationToken);
        if (user != null)
        {
            user.RoleId = updatedUser.RoleId;
            user.RoleName = updatedUser.RoleName;
            user.Role = updatedUser.Role;
            user.IsPortalAccessEnabled = updatedUser.IsPortalAccessEnabled;
            user.AllowedJobGroupIds = updatedUser.AllowedJobGroupIds ?? new List<string> { "*" };
            user.AllowedFunctions = updatedUser.AllowedFunctions ?? new List<string> { "*" };
            _context.Users.Update(user);
        }
        else
        {
            _context.Users.Add(updatedUser);
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await GetUserByIdAsync(userId, cancellationToken);
        if (user != null)
        {
            _context.Users.Remove(user);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    private void EnsureSeeded()
    {
        _context.Database.EnsureCreated();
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

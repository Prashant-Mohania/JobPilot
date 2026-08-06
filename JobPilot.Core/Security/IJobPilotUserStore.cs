using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public interface IJobPilotUserStore
{
    Task<List<JobPilotUser>> GetAllUsersAsync(CancellationToken cancellationToken = default);
    Task<JobPilotUser?> GetUserByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<JobPilotUser?> GetUserByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<JobPilotUser?> ValidateUserAsync(string username, string password, CancellationToken cancellationToken = default);
    Task CreateUserAsync(JobPilotUser user, string password, CancellationToken cancellationToken = default);
    Task UpdateUserRoleAndPermissionsAsync(string userId, JobPilotUserRole newRole, List<string> allowedFunctions, CancellationToken cancellationToken = default);
    Task SaveUserPermissionsAsync(JobPilotUser user, CancellationToken cancellationToken = default);
    Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default);
}

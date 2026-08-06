using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public interface IJobPilotRoleStore
{
    Task<List<JobPilotRoleDefinition>> GetAllRolesAsync(CancellationToken cancellationToken = default);
    Task<JobPilotRoleDefinition?> GetRoleByIdAsync(string id, CancellationToken cancellationToken = default);
    Task SaveRoleAsync(JobPilotRoleDefinition role, CancellationToken cancellationToken = default);
    Task DeleteRoleAsync(string id, CancellationToken cancellationToken = default);

    Task<List<JobPilotUserRoleAssignment>> GetAllUserAssignmentsAsync(CancellationToken cancellationToken = default);
    Task<JobPilotUserRoleAssignment?> GetUserAssignmentAsync(string userPrincipalName, CancellationToken cancellationToken = default);
    Task AssignUserRolesAsync(string userPrincipalName, List<string> roleIds, CancellationToken cancellationToken = default);
}

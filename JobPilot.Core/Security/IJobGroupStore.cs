using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public interface IJobGroupStore
{
    Task<List<JobGroupInfo>> GetAllJobGroupsAsync(CancellationToken cancellationToken = default);
    Task<JobGroupInfo?> GetJobGroupByIdAsync(string id, CancellationToken cancellationToken = default);
    Task SaveJobGroupAsync(JobGroupInfo group, CancellationToken cancellationToken = default);
    Task DeleteJobGroupAsync(string id, CancellationToken cancellationToken = default);
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public interface IJobPilotApiKeyStore
{
    Task<List<JobPilotApiKey>> GetAllApiKeysAsync(CancellationToken cancellationToken = default);
    Task<JobPilotApiKey?> GetApiKeyByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task CreateApiKeyAsync(JobPilotApiKey key, CancellationToken cancellationToken = default);
    Task RevokeApiKeyAsync(string key, CancellationToken cancellationToken = default);
}

namespace JobPilot.Access;

// Implemented by a storage package (JobPilot.Storage.EntityFrameworkCore).

public interface IUserStore
{
    Task<IReadOnlyList<JobPilotUser>> ListAsync(CancellationToken cancellationToken = default);
    Task<bool> AnyAsync(CancellationToken cancellationToken = default);
    Task<JobPilotUser?> FindByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<JobPilotUser?> FindByUsernameAsync(string normalizedUsername, CancellationToken cancellationToken = default);
    Task<JobPilotUser?> FindByExternalIdAsync(UserSource source, string externalId, CancellationToken cancellationToken = default);
    Task<JobPilotUser?> FindByEmailAsync(UserSource source, string normalizedEmail, CancellationToken cancellationToken = default);
    Task AddAsync(JobPilotUser user, CancellationToken cancellationToken = default);
    Task UpdateAsync(JobPilotUser user, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IRoleStore
{
    Task<IReadOnlyList<JobPilotRole>> ListAsync(CancellationToken cancellationToken = default);
    Task<JobPilotRole?> FindByIdAsync(string id, CancellationToken cancellationToken = default);
    Task AddAsync(JobPilotRole role, CancellationToken cancellationToken = default);
    Task UpdateAsync(JobPilotRole role, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IJobGroupStore
{
    Task<IReadOnlyList<JobGroup>> ListAsync(CancellationToken cancellationToken = default);
    Task<JobGroup?> FindByIdAsync(string id, CancellationToken cancellationToken = default);
    Task SaveAsync(JobGroup group, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IApiKeyStore
{
    Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken cancellationToken = default);
    Task<ApiKey?> FindByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<ApiKey?> FindByHashAsync(string hash, CancellationToken cancellationToken = default);
    Task AddAsync(ApiKey key, CancellationToken cancellationToken = default);
    Task UpdateAsync(ApiKey key, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface IUserPreferenceStore
{
    Task<UserPreference?> FindAsync(string userId, CancellationToken cancellationToken = default);
    Task SaveAsync(UserPreference preference, CancellationToken cancellationToken = default);
}

/// <summary>Creates or migrates the storage schema. Called once on startup before anything else touches storage.</summary>
public interface IJobPilotStorageInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}

using JobPilot.Access;
using JobPilot.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Storage;

internal abstract class EfStoreBase
{
    protected EfStoreBase(JobPilotDbContext db)
    {
        Db = db;
    }

    protected JobPilotDbContext Db { get; }

    protected async Task SaveAsync(CancellationToken cancellationToken)
    {
        await Db.SaveChangesAsync(cancellationToken);
        Db.ChangeTracker.Clear();
    }
}

internal sealed class EfUserStore : EfStoreBase, IUserStore
{
    public EfUserStore(JobPilotDbContext db) : base(db)
    {
    }

    public async Task<IReadOnlyList<JobPilotUser>> ListAsync(CancellationToken cancellationToken = default) =>
        await Db.Users.AsNoTracking().ToListAsync(cancellationToken);

    public Task<bool> AnyAsync(CancellationToken cancellationToken = default) => Db.Users.AnyAsync(cancellationToken);

    public Task<JobPilotUser?> FindByIdAsync(string id, CancellationToken cancellationToken = default) =>
        Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<JobPilotUser?> FindByUsernameAsync(string normalizedUsername, CancellationToken cancellationToken = default) =>
        Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedUsername == normalizedUsername, cancellationToken);

    public Task<JobPilotUser?> FindByExternalIdAsync(UserSource source, string externalId, CancellationToken cancellationToken = default) =>
        Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Source == source && u.ExternalId == externalId, cancellationToken);

    public Task<JobPilotUser?> FindByEmailAsync(UserSource source, string normalizedEmail, CancellationToken cancellationToken = default) =>
        Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Source == source && u.NormalizedEmail == normalizedEmail, cancellationToken);

    public async Task AddAsync(JobPilotUser user, CancellationToken cancellationToken = default)
    {
        Db.Users.Add(user);
        await SaveAsync(cancellationToken);
    }

    public async Task UpdateAsync(JobPilotUser user, CancellationToken cancellationToken = default)
    {
        Db.Users.Update(user);
        await SaveAsync(cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await Db.Users.Where(u => u.Id == id).ExecuteDeleteAsync(cancellationToken);
        await Db.Preferences.Where(p => p.UserId == id).ExecuteDeleteAsync(cancellationToken);
    }
}

internal sealed class EfRoleStore : EfStoreBase, IRoleStore
{
    public EfRoleStore(JobPilotDbContext db) : base(db)
    {
    }

    public async Task<IReadOnlyList<JobPilotRole>> ListAsync(CancellationToken cancellationToken = default) =>
        await Db.Roles.AsNoTracking().ToListAsync(cancellationToken);

    public Task<JobPilotRole?> FindByIdAsync(string id, CancellationToken cancellationToken = default) =>
        Db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task AddAsync(JobPilotRole role, CancellationToken cancellationToken = default)
    {
        Db.Roles.Add(role);
        await SaveAsync(cancellationToken);
    }

    public async Task UpdateAsync(JobPilotRole role, CancellationToken cancellationToken = default)
    {
        Db.Roles.Update(role);
        await SaveAsync(cancellationToken);
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
        Db.Roles.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class EfJobGroupStore : EfStoreBase, IJobGroupStore
{
    public EfJobGroupStore(JobPilotDbContext db) : base(db)
    {
    }

    public async Task<IReadOnlyList<JobGroup>> ListAsync(CancellationToken cancellationToken = default) =>
        await Db.JobGroups.AsNoTracking().ToListAsync(cancellationToken);

    public Task<JobGroup?> FindByIdAsync(string id, CancellationToken cancellationToken = default) =>
        Db.JobGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, cancellationToken);

    public async Task SaveAsync(JobGroup group, CancellationToken cancellationToken = default)
    {
        if (await Db.JobGroups.AnyAsync(g => g.Id == group.Id, cancellationToken))
        {
            Db.JobGroups.Update(group);
        }
        else
        {
            Db.JobGroups.Add(group);
        }

        await SaveAsync(cancellationToken);
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
        Db.JobGroups.Where(g => g.Id == id).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class EfApiKeyStore : EfStoreBase, IApiKeyStore
{
    public EfApiKeyStore(JobPilotDbContext db) : base(db)
    {
    }

    public async Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken cancellationToken = default) =>
        await Db.ApiKeys.AsNoTracking().ToListAsync(cancellationToken);

    public Task<ApiKey?> FindByIdAsync(string id, CancellationToken cancellationToken = default) =>
        Db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.Id == id, cancellationToken);

    public Task<ApiKey?> FindByHashAsync(string hash, CancellationToken cancellationToken = default) =>
        Db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.Hash == hash, cancellationToken);

    public async Task AddAsync(ApiKey key, CancellationToken cancellationToken = default)
    {
        Db.ApiKeys.Add(key);
        await SaveAsync(cancellationToken);
    }

    public async Task UpdateAsync(ApiKey key, CancellationToken cancellationToken = default)
    {
        Db.ApiKeys.Update(key);
        await SaveAsync(cancellationToken);
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
        Db.ApiKeys.Where(k => k.Id == id).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class EfUserPreferenceStore : EfStoreBase, IUserPreferenceStore
{
    public EfUserPreferenceStore(JobPilotDbContext db) : base(db)
    {
    }

    public Task<UserPreference?> FindAsync(string userId, CancellationToken cancellationToken = default) =>
        Db.Preferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    public async Task SaveAsync(UserPreference preference, CancellationToken cancellationToken = default)
    {
        if (await Db.Preferences.AnyAsync(p => p.UserId == preference.UserId, cancellationToken))
        {
            Db.Preferences.Update(preference);
        }
        else
        {
            Db.Preferences.Add(preference);
        }

        await SaveAsync(cancellationToken);
    }
}

internal sealed class EfStorageInitializer : IJobPilotStorageInitializer
{
    private readonly JobPilotDbContext _db;
    private readonly IOptions<JobPilotOptions> _options;
    private readonly ILogger<EfStorageInitializer> _logger;

    public EfStorageInitializer(JobPilotDbContext db, IOptions<JobPilotOptions> options, ILogger<EfStorageInitializer> logger)
    {
        _db = db;
        _options = options;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Value.Storage.AutoMigrate)
        {
            var pending = (await _db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pending.Count > 0)
            {
                _logger.LogWarning("JobPilot storage has {Count} pending migration(s) and AutoMigrate is off: {Migrations}", pending.Count, string.Join(", ", pending));
            }

            return;
        }

        await _db.Database.MigrateAsync(cancellationToken);
    }
}

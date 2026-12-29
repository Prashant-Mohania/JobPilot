using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Access;

public static class JobPilotClaims
{
    public const string UserId = "jp:uid";
    public const string SecurityStamp = "jp:stamp";
    public const string ApiKeyId = "jp:key";
    public const string AuthenticationType = "JobPilot";
}

public enum AccessKind
{
    User,
    ApiKey
}

/// <summary>What the current caller is, and what they may do. Resolved fresh (with a short cache) on each request.</summary>
public sealed record JobPilotAccess(
    AccessKind Kind,
    string Id,
    string DisplayName,
    JobPilotRole Role,
    bool AllGroups,
    IReadOnlySet<string> GroupIds)
{
    public bool CanManageAccess => Kind == AccessKind.User && Role.CanManageAccess;
    public bool CanControlHost => Role.CanControlHost;

    /// <summary>Admins always see every group, whatever their group list says.</summary>
    public bool SeesAllGroups => AllGroups || Role.CanManageAccess;
}

public interface IAccessResolver
{
    Task<JobPilotAccess?> ResolveAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken = default);

    /// <summary>Drops cached access so the next request sees changes immediately.</summary>
    void Invalidate(string userOrKeyId);

    void InvalidateAll();

    /// <summary>
    /// Raised by <see cref="Invalidate"/> with the id, and by <see cref="InvalidateAll"/> with null, so open pages and other
    /// servers notice.
    /// </summary>
    event Action<string?>? Invalidated;

    /// <summary>Drops cached access (null means everyone's) without raising <see cref="Invalidated"/>, for changes made on another server.</summary>
    void Drop(string? userOrKeyId);
}

public static class ApiKeyHasher
{
    public const string KeyPrefix = "jp_";

    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return KeyPrefix + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string Hash(string key)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()));
        return Convert.ToHexString(digest);
    }

    public static string PrefixOf(string key) => key.Length <= 11 ? key : key[..11];
}

internal sealed class AccessResolver : IAccessResolver
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LastUsedWriteInterval = TimeSpan.FromMinutes(5);

    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory _scopeFactory;
    private CancellationTokenSource _generation = new();

    public AccessResolver(IMemoryCache cache, IServiceScopeFactory scopeFactory)
    {
        _cache = cache;
        _scopeFactory = scopeFactory;
    }

    public async Task<JobPilotAccess?> ResolveAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken = default)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var userId = principal.FindFirstValue(JobPilotClaims.UserId);
        if (!string.IsNullOrEmpty(userId))
        {
            var stamp = principal.FindFirstValue(JobPilotClaims.SecurityStamp);
            var cached = await GetOrLoadAsync("u:" + userId, () => LoadUserAsync(userId, cancellationToken));
            return cached is not null && cached.Stamp == stamp ? cached.Access : null;
        }

        var keyId = principal.FindFirstValue(JobPilotClaims.ApiKeyId);
        if (!string.IsNullOrEmpty(keyId))
        {
            var cached = await GetOrLoadAsync("k:" + keyId, () => LoadKeyAsync(keyId, cancellationToken));
            return cached?.Access;
        }

        return null;
    }

    public event Action<string?>? Invalidated;

    public void Invalidate(string userOrKeyId)
    {
        Drop(userOrKeyId);
        Invalidated?.Invoke(userOrKeyId);
    }

    public void InvalidateAll()
    {
        Drop(null);
        Invalidated?.Invoke(null);
    }

    public void Drop(string? userOrKeyId)
    {
        if (userOrKeyId is not null)
        {
            _cache.Remove("u:" + userOrKeyId);
            _cache.Remove("k:" + userOrKeyId);
            return;
        }

        var old = Interlocked.Exchange(ref _generation, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
    }

    private async Task<CachedAccess?> GetOrLoadAsync(string key, Func<Task<CachedAccess?>> load)
    {
        if (_cache.TryGetValue(key, out CachedAccess? hit))
        {
            return hit;
        }

        var loaded = await load();
        var options = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheDuration };
        options.AddExpirationToken(new Microsoft.Extensions.Primitives.CancellationChangeToken(_generation.Token));
        _cache.Set(key, loaded, options);
        return loaded;
    }

    private async Task<CachedAccess?> LoadUserAsync(string userId, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        var roles = scope.ServiceProvider.GetRequiredService<IRoleStore>();

        var user = await users.FindByIdAsync(userId, cancellationToken);
        if (user is null || !user.IsEnabled)
        {
            return null;
        }

        var role = await roles.FindByIdAsync(user.RoleId, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var access = new JobPilotAccess(AccessKind.User, user.Id, user.DisplayName, role, user.AllGroups,
            new HashSet<string>(user.GroupIds, StringComparer.OrdinalIgnoreCase));
        return new CachedAccess(access, user.SecurityStamp);
    }

    private async Task<CachedAccess?> LoadKeyAsync(string keyId, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var keys = scope.ServiceProvider.GetRequiredService<IApiKeyStore>();
        var roles = scope.ServiceProvider.GetRequiredService<IRoleStore>();

        var key = await keys.FindByIdAsync(keyId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (key is null || !key.IsActive(now))
        {
            return null;
        }

        var role = await roles.FindByIdAsync(key.RoleId, cancellationToken);
        if (role is null || role.CanManageAccess)
        {
            return null;
        }

        if (key.LastUsedAt is null || now - key.LastUsedAt > LastUsedWriteInterval)
        {
            key.LastUsedAt = now;
            await keys.UpdateAsync(key, cancellationToken);
        }

        var access = new JobPilotAccess(AccessKind.ApiKey, key.Id, key.Name, role, key.AllGroups,
            new HashSet<string>(key.GroupIds, StringComparer.OrdinalIgnoreCase));
        return new CachedAccess(access, null);
    }

    private sealed record CachedAccess(JobPilotAccess Access, string? Stamp);
}

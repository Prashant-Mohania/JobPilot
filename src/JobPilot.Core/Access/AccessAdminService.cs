using System.Security.Cryptography;
using JobPilot.Jobs;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace JobPilot.Access;

public sealed record UserInput(
    string Username,
    string DisplayName,
    string? Email,
    UserSource Source,
    string? ExternalId,
    string RoleId,
    bool AllGroups,
    IReadOnlyList<string> GroupIds,
    bool IsEnabled);

public sealed record CreatedUser(JobPilotUser User, string? TemporaryPassword);

public sealed record RoleInput(string Name, string? Description, IReadOnlyList<RoleRule> Rules, bool CanControlHost);

public sealed record JobGroupInput(string Name, string? Description, string Color, IReadOnlyList<string> ManualFunctions);

public sealed record ApiKeyInput(string Name, string RoleId, bool AllGroups, IReadOnlyList<string> GroupIds, DateTimeOffset? ExpiresAt);

public sealed record CreatedApiKey(ApiKey Key, string Secret);

/// <summary>
/// Everything under Access in the dashboard. Every method requires the caller's role to have
/// "manage access" (the built-in Admin role). Only admins can let people in.
/// </summary>
public sealed class AccessAdminService
{
    private readonly IJobPilotPrincipalAccessor _principal;
    private readonly IAccessResolver _resolver;
    private readonly IUserStore _users;
    private readonly IRoleStore _roles;
    private readonly IJobGroupStore _groups;
    private readonly IApiKeyStore _keys;
    private readonly IPasswordHasher<JobPilotUser> _hasher;
    private readonly FunctionGroupIndex _groupIndex;
    private readonly ILogger<AccessAdminService> _logger;

    public AccessAdminService(IJobPilotPrincipalAccessor principal, IAccessResolver resolver, IUserStore users, IRoleStore roles,
        IJobGroupStore groups, IApiKeyStore keys, IPasswordHasher<JobPilotUser> hasher, FunctionGroupIndex groupIndex,
        ILogger<AccessAdminService> logger)
    {
        _principal = principal;
        _resolver = resolver;
        _users = users;
        _roles = roles;
        _groups = groups;
        _keys = keys;
        _hasher = hasher;
        _groupIndex = groupIndex;
        _logger = logger;
    }

    // ---- Users --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<JobPilotUser>> ListUsersAsync(CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        return (await _users.ListAsync(cancellationToken)).OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Adds a person. Local users get a temporary password they must change at first sign-in.
    /// Entra ID, LDAP and remote-endpoint users get no password; they prove who they are there,
    /// and this record is what lets them in.
    /// </summary>
    public async Task<CreatedUser> CreateUserAsync(UserInput input, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        AccountService.ValidateUsername(input.Username);
        await ValidateUserInputAsync(input, existingId: null, cancellationToken);

        var user = new JobPilotUser();
        Apply(user, input);

        string? temporaryPassword = null;
        if (user.Source == UserSource.Local)
        {
            temporaryPassword = GenerateTemporaryPassword();
            user.PasswordHash = _hasher.HashPassword(user, temporaryPassword);
            user.MustChangePassword = true;
        }

        await _users.AddAsync(user, cancellationToken);
        _logger.LogInformation("{Admin} added user {Username} ({Source}) with role {Role}.", admin.DisplayName, user.Username, user.Source, user.RoleId);
        return new CreatedUser(user, temporaryPassword);
    }

    public async Task UpdateUserAsync(string id, UserInput input, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        var user = await _users.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("User not found.");
        await ValidateUserInputAsync(input, id, cancellationToken);

        var losingAdmin = user.RoleId == BuiltInRoles.AdminId && user.IsEnabled && (input.RoleId != BuiltInRoles.AdminId || !input.IsEnabled);
        if (losingAdmin)
        {
            await EnsureAnotherAdminAsync(user.Id, cancellationToken);
        }

        var sourceChanged = user.Source != input.Source;
        Apply(user, input);
        if (sourceChanged && user.Source != UserSource.Local)
        {
            user.PasswordHash = null;
            user.MustChangePassword = false;
        }

        user.SecurityStamp = JobPilotUser.NewStamp();
        await _users.UpdateAsync(user, cancellationToken);
        _resolver.Invalidate(user.Id);
        _logger.LogInformation("{Admin} updated user {Username}.", admin.DisplayName, user.Username);
    }

    public async Task<string> ResetPasswordAsync(string id, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        var user = await _users.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("User not found.");
        if (user.Source != UserSource.Local)
        {
            throw new JobPilotValidationException("This user's password is managed outside JobPilot.");
        }

        var password = GenerateTemporaryPassword();
        user.PasswordHash = _hasher.HashPassword(user, password);
        user.MustChangePassword = true;
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.SecurityStamp = JobPilotUser.NewStamp();
        await _users.UpdateAsync(user, cancellationToken);
        _resolver.Invalidate(user.Id);
        _logger.LogInformation("{Admin} reset the password of {Username}.", admin.DisplayName, user.Username);
        return password;
    }

    public async Task DeleteUserAsync(string id, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        if (admin.Id == id)
        {
            throw new JobPilotValidationException("You can't remove your own account.");
        }

        var user = await _users.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("User not found.");
        if (user.RoleId == BuiltInRoles.AdminId && user.IsEnabled)
        {
            await EnsureAnotherAdminAsync(user.Id, cancellationToken);
        }

        await _users.DeleteAsync(id, cancellationToken);
        _resolver.Invalidate(id);
        _logger.LogInformation("{Admin} removed user {Username}.", admin.DisplayName, user.Username);
    }

    // ---- Roles --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<JobPilotRole>> ListRolesAsync(CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        return (await _roles.ListAsync(cancellationToken))
            .OrderBy(r => !r.IsBuiltIn).ThenBy(r => RoleOrder(r.Id)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<JobPilotRole> CreateRoleAsync(RoleInput input, CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        await ValidateRoleAsync(input, null, cancellationToken);
        var role = new JobPilotRole
        {
            Name = input.Name.Trim(),
            Description = input.Description?.Trim(),
            Rules = input.Rules.Select(Clone).ToList(),
            CanControlHost = input.CanControlHost
        };
        await _roles.AddAsync(role, cancellationToken);
        return role;
    }

    public async Task UpdateRoleAsync(string id, RoleInput input, CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        var role = await _roles.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("Role not found.");
        if (role.IsBuiltIn)
        {
            throw new JobPilotValidationException("Built-in roles can't be changed. Create a new role instead.");
        }

        await ValidateRoleAsync(input, id, cancellationToken);
        role.Name = input.Name.Trim();
        role.Description = input.Description?.Trim();
        role.Rules = input.Rules.Select(Clone).ToList();
        role.CanControlHost = input.CanControlHost;
        await _roles.UpdateAsync(role, cancellationToken);
        _resolver.InvalidateAll();
    }

    public async Task DeleteRoleAsync(string id, CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        var role = await _roles.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("Role not found.");
        if (role.IsBuiltIn)
        {
            throw new JobPilotValidationException("Built-in roles can't be deleted.");
        }

        var usedByUsers = (await _users.ListAsync(cancellationToken)).Count(u => u.RoleId == id);
        var usedByKeys = (await _keys.ListAsync(cancellationToken)).Count(k => k.RoleId == id && k.RevokedAt is null);
        if (usedByUsers + usedByKeys > 0)
        {
            throw new JobPilotValidationException($"This role is used by {usedByUsers} user(s) and {usedByKeys} API key(s). Move them to another role first.");
        }

        await _roles.DeleteAsync(id, cancellationToken);
    }

    // ---- Job groups ---------------------------------------------------------------------------

    public async Task<IReadOnlyList<JobGroup>> ListGroupsAsync(CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        return (await _groups.ListAsync(cancellationToken)).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<JobGroup> SaveGroupAsync(string? id, JobGroupInput input, CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new JobPilotValidationException("Give the group a name.");
        }

        var group = id is null ? new JobGroup() : await _groups.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("Group not found.");
        group.Name = input.Name.Trim();
        group.Description = input.Description?.Trim();
        group.Color = NormalizeColor(input.Color);
        group.ManualFunctions = input.ManualFunctions
            .Select(f => f.Trim()).Where(f => f.Length > 0)
            .Where(f => !group.CodeFunctions.Contains(f, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await _groups.SaveAsync(group, cancellationToken);
        _groupIndex.Invalidate();
        _resolver.InvalidateAll();
        return group;
    }

    public async Task DeleteGroupAsync(string id, CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        var group = await _groups.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("Group not found.");
        if (group.IsCodeDefined)
        {
            throw new JobPilotValidationException("This group is declared in code with [JobGroup]. Remove the attribute to remove the group.");
        }

        await _groups.DeleteAsync(id, cancellationToken);
        _groupIndex.Invalidate();
        _resolver.InvalidateAll();
    }

    // ---- API keys -----------------------------------------------------------------------------

    public async Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken cancellationToken = default)
    {
        await DemandAdminAsync(cancellationToken);
        return (await _keys.ListAsync(cancellationToken))
            .OrderBy(k => k.RevokedAt is not null).ThenByDescending(k => k.CreatedAt).ToList();
    }

    public async Task<CreatedApiKey> CreateApiKeyAsync(ApiKeyInput input, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new JobPilotValidationException("Give the key a name.");
        }

        var role = await _roles.FindByIdAsync(input.RoleId, cancellationToken) ?? throw new JobPilotValidationException("Pick a role.");
        if (role.CanManageAccess)
        {
            throw new JobPilotValidationException("API keys can't have a role that manages access.");
        }

        if (input.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow)
        {
            throw new JobPilotValidationException("The expiry date must be in the future.");
        }

        var secret = ApiKeyHasher.Generate();
        var key = new ApiKey
        {
            Name = input.Name.Trim(),
            Prefix = ApiKeyHasher.PrefixOf(secret),
            Hash = ApiKeyHasher.Hash(secret),
            RoleId = role.Id,
            AllGroups = input.AllGroups,
            GroupIds = input.AllGroups ? new List<string>() : input.GroupIds.Distinct().ToList(),
            CreatedBy = admin.DisplayName,
            ExpiresAt = input.ExpiresAt
        };
        await _keys.AddAsync(key, cancellationToken);
        _logger.LogInformation("{Admin} created API key {Name} ({Prefix}).", admin.DisplayName, key.Name, key.Prefix);
        return new CreatedApiKey(key, secret);
    }

    public async Task RevokeApiKeyAsync(string id, CancellationToken cancellationToken = default)
    {
        var admin = await DemandAdminAsync(cancellationToken);
        var key = await _keys.FindByIdAsync(id, cancellationToken) ?? throw new NotFoundException("API key not found.");
        if (key.FromConfig)
        {
            throw new JobPilotValidationException("This key is defined in appsettings.json. Remove it there.");
        }

        key.RevokedAt ??= DateTimeOffset.UtcNow;
        await _keys.UpdateAsync(key, cancellationToken);
        _resolver.Invalidate(id);
        _logger.LogInformation("{Admin} revoked API key {Name} ({Prefix}).", admin.DisplayName, key.Name, key.Prefix);
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private async Task<JobPilotAccess> DemandAdminAsync(CancellationToken cancellationToken)
    {
        var access = await _resolver.ResolveAsync(await _principal.GetPrincipalAsync(), cancellationToken);
        if (access is null || !access.CanManageAccess)
        {
            throw new ForbiddenException("Only admins can manage access.");
        }

        return access;
    }

    private async Task ValidateUserInputAsync(UserInput input, string? existingId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.DisplayName))
        {
            throw new JobPilotValidationException("Enter a display name.");
        }

        if (await _roles.FindByIdAsync(input.RoleId, cancellationToken) is null)
        {
            throw new JobPilotValidationException("Pick a role.");
        }

        if (input.Source == UserSource.EntraId && string.IsNullOrWhiteSpace(input.Email) && string.IsNullOrWhiteSpace(input.ExternalId))
        {
            throw new JobPilotValidationException("Microsoft Entra ID users need an email address or object id.");
        }

        if (existingId is null || input.Username is not null)
        {
            var clash = await _users.FindByUsernameAsync(JobPilotUser.Normalize(input.Username ?? string.Empty), cancellationToken);
            if (clash is not null && clash.Id != existingId)
            {
                throw new JobPilotValidationException("That username is already taken.");
            }
        }

        if (!input.AllGroups && input.GroupIds.Count == 0)
        {
            throw new JobPilotValidationException("Pick at least one job group, or allow all groups.");
        }
    }

    private static void Apply(JobPilotUser user, UserInput input)
    {
        user.Username = input.Username.Trim();
        user.NormalizedUsername = JobPilotUser.Normalize(input.Username);
        user.DisplayName = input.DisplayName.Trim();
        user.Email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        user.NormalizedEmail = user.Email is null ? null : JobPilotUser.Normalize(user.Email);
        user.Source = input.Source;
        user.ExternalId = input.Source == UserSource.Local || string.IsNullOrWhiteSpace(input.ExternalId) ? null : input.ExternalId.Trim();
        user.RoleId = input.RoleId;
        user.AllGroups = input.AllGroups;
        user.GroupIds = input.AllGroups ? new List<string>() : input.GroupIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        user.IsEnabled = input.IsEnabled;
    }

    private async Task EnsureAnotherAdminAsync(string exceptUserId, CancellationToken cancellationToken)
    {
        var others = (await _users.ListAsync(cancellationToken))
            .Count(u => u.Id != exceptUserId && u.IsEnabled && u.RoleId == BuiltInRoles.AdminId);
        if (others == 0)
        {
            throw new JobPilotValidationException("JobPilot needs at least one active admin. Make someone else an admin first.");
        }
    }

    private async Task ValidateRoleAsync(RoleInput input, string? existingId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new JobPilotValidationException("Give the role a name.");
        }

        if (input.Rules.Count == 0)
        {
            throw new JobPilotValidationException("Add at least one permission rule.");
        }

        if (input.Rules.Any(r => string.IsNullOrWhiteSpace(r.Pattern)))
        {
            throw new JobPilotValidationException("Every rule needs a function pattern, for example Payment.* or *.");
        }

        var clash = (await _roles.ListAsync(cancellationToken))
            .Any(r => r.Id != existingId && string.Equals(r.Name, input.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (clash)
        {
            throw new JobPilotValidationException("A role with that name already exists.");
        }
    }

    private static RoleRule Clone(RoleRule rule) => new()
    {
        Pattern = rule.Pattern.Trim(),
        Permissions = rule.Permissions == Permission.None ? Permission.None : rule.Permissions | Permission.View
    };

    private static int RoleOrder(string id) => id switch
    {
        BuiltInRoles.AdminId => 0,
        BuiltInRoles.ManagerId => 1,
        BuiltInRoles.OperatorId => 2,
        BuiltInRoles.ViewerId => 3,
        _ => 4
    };

    private static string NormalizeColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit) ? color.ToLowerInvariant() : "#3b82f6";

    private static readonly string[] Words =
    {
        "amber", "birch", "cedar", "delta", "ember", "fjord", "grove", "harbor", "island", "juniper", "kestrel", "lagoon",
        "maple", "nectar", "orbit", "pebble", "quartz", "river", "summit", "timber", "umber", "velvet", "willow", "zephyr"
    };

    /// <summary>Readable, 20+ character temporary password, for example <c>Maple-Orbit-Cedar-48</c>.</summary>
    internal static string GenerateTemporaryPassword()
    {
        static string Word() => Words[RandomNumberGenerator.GetInt32(Words.Length)];
        static string Cap(string w) => char.ToUpperInvariant(w[0]) + w[1..];
        return $"{Cap(Word())}-{Cap(Word())}-{Cap(Word())}-{RandomNumberGenerator.GetInt32(10, 100)}";
    }
}

namespace JobPilot.Access;

/// <summary>Actions on jobs. Host control and access management are role-level flags, not per function.</summary>
[Flags]
public enum Permission
{
    None = 0,
    View = 1,
    Run = 2,
    Pause = 4,
    Cancel = 8,
    Edit = 16,
    Delete = 32,
    All = View | Run | Pause | Cancel | Edit | Delete
}

public enum UserSource
{
    Local,
    EntraId,
    Ldap,
    RemoteEndpoint
}

public sealed class JobPilotUser
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Username { get; set; } = string.Empty;
    public string NormalizedUsername { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NormalizedEmail { get; set; }
    public UserSource Source { get; set; }

    /// <summary>The id at the identity provider: Entra object id, LDAP login or remote username. Null for local users.</summary>
    public string? ExternalId { get; set; }

    public string? PasswordHash { get; set; }
    public string RoleId { get; set; } = BuiltInRoles.ViewerId;
    public bool AllGroups { get; set; } = true;
    public List<string> GroupIds { get; set; } = new();
    public bool IsEnabled { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public int FailedSignIns { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>Changes whenever access changes; existing sessions with an older stamp are signed out.</summary>
    public string SecurityStamp { get; set; } = NewStamp();

    public static string NewStamp() => Guid.NewGuid().ToString("N");

    public static string Normalize(string value) => value.Trim().ToUpperInvariant();
}

public sealed class RoleRule
{
    /// <summary>Function name pattern. <c>*</c> matches any run of characters, <c>?</c> one character.</summary>
    public string Pattern { get; set; } = "*";

    public Permission Permissions { get; set; }
}

public sealed class JobPilotRole
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsBuiltIn { get; set; }

    /// <summary>Evaluated in order; the first rule whose pattern matches a function decides.</summary>
    public List<RoleRule> Rules { get; set; } = new();

    public bool CanControlHost { get; set; }
    public bool CanManageAccess { get; set; }
}

public sealed class JobGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Color { get; set; } = "#3b82f6";

    /// <summary>Functions declared with <c>[JobGroup]</c> in code. Refreshed on every start.</summary>
    public List<string> CodeFunctions { get; set; } = new();

    /// <summary>Functions added in the dashboard.</summary>
    public List<string> ManualFunctions { get; set; } = new();

    public bool IsCodeDefined { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public IEnumerable<string> AllFunctions => CodeFunctions.Concat(ManualFunctions).Distinct(StringComparer.OrdinalIgnoreCase);
}

public sealed class ApiKey
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;

    /// <summary>First characters of the key, shown so people can tell keys apart.</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>SHA-256 of the full key, hex encoded.</summary>
    public string Hash { get; set; } = string.Empty;

    public string RoleId { get; set; } = BuiltInRoles.ViewerId;
    public bool AllGroups { get; set; } = true;
    public List<string> GroupIds { get; set; } = new();
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool FromConfig { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);
}

public sealed class UserPreference
{
    public string UserId { get; set; } = string.Empty;
    public string? Mode { get; set; }
    public string? Scheme { get; set; }
    public string? TimeZoneId { get; set; }
    public bool Use24HourClock { get; set; } = true;
    public int PageSize { get; set; } = 25;
    public bool LiveUpdates { get; set; } = true;
}

public static class BuiltInRoles
{
    public const string AdminId = "admin";
    public const string ManagerId = "manager";
    public const string OperatorId = "operator";
    public const string ViewerId = "viewer";

    public static IReadOnlyList<JobPilotRole> Create() => new[]
    {
        new JobPilotRole
        {
            Id = AdminId, Name = "Admin", IsBuiltIn = true, CanControlHost = true, CanManageAccess = true,
            Description = "Everything, including users, roles, job groups and API keys.",
            Rules = { new RoleRule { Pattern = "*", Permissions = Permission.All } }
        },
        new JobPilotRole
        {
            Id = ManagerId, Name = "Manager", IsBuiltIn = true, CanControlHost = true,
            Description = "Create, edit, run and delete jobs, and control the scheduler host.",
            Rules = { new RoleRule { Pattern = "*", Permissions = Permission.All } }
        },
        new JobPilotRole
        {
            Id = OperatorId, Name = "Operator", IsBuiltIn = true,
            Description = "Run, pause and stop jobs. Can't edit or delete them.",
            Rules = { new RoleRule { Pattern = "*", Permissions = Permission.View | Permission.Run | Permission.Pause | Permission.Cancel } }
        },
        new JobPilotRole
        {
            Id = ViewerId, Name = "Viewer", IsBuiltIn = true,
            Description = "Read-only.",
            Rules = { new RoleRule { Pattern = "*", Permissions = Permission.View } }
        }
    };
}

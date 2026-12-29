using System.Reflection;
using System.Text.Json.Serialization;

namespace JobPilot.Options;

/// <summary>Bound from the <c>JobPilot</c> configuration section.</summary>
public sealed class JobPilotOptions
{
    public const string SectionName = "JobPilot";

    /// <summary>Where the dashboard lives, for example <c>/jobpilot</c>. The REST API is under <c>{RoutePath}/api/v1</c>.</summary>
    public string RoutePath { get; set; } = "/jobpilot";

    /// <summary>Default display time zone (Windows or IANA id). Users can override it in Settings.</summary>
    public string? TimeZoneId { get; set; }

    public BrandingOptions Branding { get; set; } = new();
    public AppearanceOptions Appearance { get; set; } = new();
    public JobPilotAuthenticationOptions Authentication { get; set; } = new();
    public LiveUpdateOptions LiveUpdates { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();
    public List<CustomPageOptions> CustomPages { get; set; } = new();

    /// <summary>Assemblies holding the host's custom pages (Razor components with <c>@page</c>).</summary>
    [JsonIgnore]
    public List<Assembly> AdditionalAssemblies { get; set; } = new();

    public string NormalizedRoutePath
    {
        get
        {
            var path = string.IsNullOrWhiteSpace(RoutePath) ? "/jobpilot" : RoutePath.Trim();
            if (!path.StartsWith('/')) path = "/" + path;
            return path.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/jobpilot";
        }
    }
}

public sealed class BrandingOptions
{
    public string Title { get; set; } = "JobPilot";
    public string? Subtitle { get; set; }
    public string? LogoUrl { get; set; }
}

public sealed class AppearanceOptions
{
    /// <summary><c>dark</c>, <c>light</c> or <c>system</c>.</summary>
    public string DefaultMode { get; set; } = "dark";

    /// <summary><c>amber</c>, <c>ocean</c>, <c>teal</c>, <c>violet</c>, <c>magenta</c>, <c>graphite</c> or <c>company</c>.</summary>
    public string DefaultScheme { get; set; } = "amber";

    /// <summary>Hex colour for the Company scheme, for example <c>#84CC16</c>. The scheme is hidden when unset.</summary>
    public string? BrandColor { get; set; }
}

public sealed class LiveUpdateOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>How often to check a scheduler that can't report its own changes, while somebody has the dashboard open.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>How often to check a scheduler that reports its changes, to catch any it missed.</summary>
    public TimeSpan SafetyCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class StorageOptions
{
    /// <summary>Apply JobPilot's database migrations on startup.</summary>
    public bool AutoMigrate { get; set; } = true;

    /// <summary>
    /// How long JobPilot keeps the runs it records for schedulers without a history of their own (Quartz.NET).
    /// Zero or less keeps them forever.
    /// </summary>
    public int KeepRunHistoryDays { get; set; } = 30;
}

public sealed class CustomPageOptions
{
    public string Title { get; set; } = string.Empty;

    /// <summary>Route relative to <see cref="JobPilotOptions.RoutePath"/>, for example <c>reports</c>.</summary>
    public string Route { get; set; } = string.Empty;

    public string Icon { get; set; } = "document";
    public bool AdminOnly { get; set; }
}

public sealed class JobPilotAuthenticationOptions
{
    /// <summary>
    /// Local username/password accounts. Always usable for accounts an admin created; set to false to hide
    /// the password form when everyone signs in with Microsoft Entra ID.
    /// </summary>
    public bool PasswordSignInEnabled { get; set; } = true;

    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromHours(8);
    public LockoutOptions Lockout { get; set; } = new();

    /// <summary>When true, <c>/setup</c> asks for a one-time token that is written to the server log.</summary>
    public bool RequireSetupToken { get; set; }

    public RemoteEndpointOptions RemoteEndpoint { get; set; } = new();
    public LdapOptions Ldap { get; set; } = new();
    public EntraIdOptions EntraId { get; set; } = new();

    /// <summary>API keys defined in configuration. They show read-only in the dashboard.</summary>
    public List<ConfiguredApiKey> ApiKeys { get; set; } = new();

    /// <summary>Optional host authorization policy applied on top of JobPilot's own rules.</summary>
    public string? HostAuthorizationPolicy { get; set; }
}

public sealed class LockoutOptions
{
    public int MaxFailedAttempts { get; set; } = 5;
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>Validates passwords against your own login endpoint. Users still have to be added in JobPilot first.</summary>
public sealed class RemoteEndpointOptions
{
    public bool Enabled { get; set; }
    public string LoginUrl { get; set; } = string.Empty;
    public string HttpMethod { get; set; } = "POST";
    public string UsernameField { get; set; } = "username";
    public string PasswordField { get; set; } = "password";
    public Dictionary<string, string> Headers { get; set; } = new();
    public Dictionary<string, string> Body { get; set; } = new();

    /// <summary>Dot path in the JSON response that must be truthy, for example <c>data.ok</c>. Empty means any 2xx counts.</summary>
    public string? SuccessJsonPath { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Validates passwords with an LDAP bind. Users still have to be added in JobPilot first.</summary>
public sealed class LdapOptions
{
    public bool Enabled { get; set; }
    public string Server { get; set; } = string.Empty;
    public int Port { get; set; } = 389;
    public bool UseSsl { get; set; }

    /// <summary>How to build the bind name. <c>{username}</c> is replaced, for example <c>{username}@company.local</c> or <c>COMPANY\{username}</c>.</summary>
    public string BindFormat { get; set; } = "{username}";

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}

public sealed class EntraIdOptions
{
    public bool Enabled { get; set; }
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Relative to the dashboard route. Register <c>{site}{RoutePath}{CallbackPath}</c> as the redirect URI.</summary>
    public string CallbackPath { get; set; } = "/signin-oidc";

    public string ButtonText { get; set; } = "Continue with Microsoft";
}

public sealed class ConfiguredApiKey
{
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;

    /// <summary>Role id or name, for example <c>operator</c>. Roles that can manage access are rejected.</summary>
    public string Role { get; set; } = "viewer";

    public List<string> JobGroups { get; set; } = new();
}

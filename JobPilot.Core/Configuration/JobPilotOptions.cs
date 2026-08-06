namespace JobPilot.Core.Configuration;

public class JobPilotOptions
{
    public string DashboardTitle { get; set; } = "JobPilot Dashboard";
    public string DashboardSubtitle { get; set; } = "Monitor jobs, performance metrics, and error logs in real time";
    public string LogoUrl { get; set; } = string.Empty;
    public string BrandTitle { get; set; } = "JobPilot";
    public string BrandSubtitle { get; set; } = "CONTROL CENTER";
    public string PrimaryColor { get; set; } = "#3b82f6";
    public string SecondaryColor { get; set; } = "#1e293b";
    public bool DarkMode { get; set; } = true;
    public string RoutePath { get; set; } = "/jobpilot";
    public string? TimeZoneId { get; set; }
    public JobPilotAuthenticationOptions Authentication { get; set; } = new();
    public bool ShowChainTickers { get; set; } = false;
    public bool ShowSettings { get; set; } = false;
    public string DatabaseProvider { get; set; } = "Sqlite";
    public string ConnectionString { get; set; } = "Data Source=tickerq-webadmin.db";
    public System.Collections.Generic.List<CustomPageOption> CustomPages { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Collections.Generic.List<System.Reflection.Assembly> AdditionalAssemblies { get; set; } = new();
}

public class CustomPageOption
{
    public string Title { get; set; } = string.Empty;
    public string Route { get; set; } = string.Empty; // e.g. "my-custom-page" (relative to RoutePath) or absolute path
    public string IconName { get; set; } = "Document"; // Icon key from Fluent UI
    public bool ShowForAdminOnly { get; set; } = false; // true if restricted to Administrators
}

public class JobPilotAuthenticationOptions
{
    public JobPilotAuthenticationMode Mode { get; set; } = JobPilotAuthenticationMode.None;
    public BasicAuthenticationOptions Basic { get; set; } = new();
    public RemoteEndpointAuthenticationOptions RemoteEndpoint { get; set; } = new();
    public AzureEntraIdAuthenticationOptions AzureEntraId { get; set; } = new();
    public LdapAuthenticationOptions Ldap { get; set; } = new();
    public RbacOptions Rbac { get; set; } = new();
    public List<JobPilot.Abstractions.Models.JobPilotApiKey> ApiKeys { get; set; } = new();
    public string? HostAuthorizationPolicy { get; set; }
}

public enum JobPilotAuthenticationMode
{
    None = 0,
    Basic = 1,
    RemoteEndpoint = 2,
    AzureEntraId = 3,
    ApiKey = 4,
    CustomPolicy = 5,
    Windows = 6,
    ActiveDirectoryLdap = 7
}

public class RbacOptions
{
    public bool Enabled { get; set; } = true;
    public Dictionary<string, JobPilot.Abstractions.Models.JobPilotUserRole> RoleMappings { get; set; } = new(System.StringComparer.OrdinalIgnoreCase)
    {
        { "Administrator", JobPilot.Abstractions.Models.JobPilotUserRole.Admin },
        { "Admin", JobPilot.Abstractions.Models.JobPilotUserRole.Admin },
        { "Manager", JobPilot.Abstractions.Models.JobPilotUserRole.Manager },
        { "Operator", JobPilot.Abstractions.Models.JobPilotUserRole.Operator },
        { "Viewer", JobPilot.Abstractions.Models.JobPilotUserRole.Viewer }
    };
    public List<JobPilot.Abstractions.Models.JobPermissionRule> JobRules { get; set; } = new();
}

public class BasicAuthenticationOptions
{
    public string Username { get; set; } = "admin";
    public string Password { get; set; } = string.Empty;
}

public class RemoteEndpointAuthenticationOptions
{
    public string LoginUrl { get; set; } = string.Empty;
    public string HttpMethod { get; set; } = "POST";
    public string UsernameField { get; set; } = "username";
    public string PasswordField { get; set; } = "password";
    public Dictionary<string, string> Headers { get; set; } = new();
    public Dictionary<string, string> Body { get; set; } = new();
    public string? SuccessJsonPath { get; set; }
    public string? PrincipalNameJsonPath { get; set; } = "username";
    public string? DisplayNameJsonPath { get; set; } = "firstName";
    public string? EmailJsonPath { get; set; } = "email";
    public string? RolesJsonPath { get; set; }
    public string? AccessTokenJsonPath { get; set; }
    public string? SessionExpiresAtJsonPath { get; set; }
    public string? SessionTtlMinutesJsonPath { get; set; }
    public string DefaultRole { get; set; } = "Administrator";
}

public class AzureEntraIdAuthenticationOptions
{
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string CallbackPath { get; set; } = "/signin-oidc";
    public string SignedOutCallbackPath { get; set; } = "/signout-callback-oidc";
    public string[] Scopes { get; set; } = ["openid", "profile", "email"];
}

public class LdapAuthenticationOptions
{
    public string Domain { get; set; } = string.Empty; // e.g. "company.local" or "MYDOMAIN"
    public string Container { get; set; } = string.Empty; // e.g. "OU=Users,DC=company,DC=local"
    public string LdapServer { get; set; } = string.Empty; // e.g. "dc01.company.local"
    public int Port { get; set; } = 389;
    public bool UseSsl { get; set; }
}

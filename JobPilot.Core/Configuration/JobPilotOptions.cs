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
}

public class JobPilotAuthenticationOptions
{
    public JobPilotAuthenticationMode Mode { get; set; } = JobPilotAuthenticationMode.None;
    public BasicAuthenticationOptions Basic { get; set; } = new();
    public RemoteEndpointAuthenticationOptions RemoteEndpoint { get; set; } = new();
    public AzureEntraIdAuthenticationOptions AzureEntraId { get; set; } = new();
}

public enum JobPilotAuthenticationMode
{
    None = 0,
    Basic = 1,
    RemoteEndpoint = 2,
    AzureEntraId = 3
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

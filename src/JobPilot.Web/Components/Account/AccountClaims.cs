namespace JobPilot.Web.Components.Account;

internal static class AccountClaims
{
    /// <summary>Present on sessions that signed in with a temporary password.</summary>
    public const string MustChangePassword = JobPilot.Web.Auth.JobPilotAuth.MustChangePasswordClaim;
}

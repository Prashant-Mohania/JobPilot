using System.Net;
using JobPilot.Core.Configuration;
using Microsoft.AspNetCore.Components;

namespace JobPilot.Web.Services;

/// <summary>
/// Scoped service that checks HTTP responses for 401 Unauthorized and triggers a redirect to login.
/// Used by Blazor Server components when making external API calls.
/// </summary>
public class JobPilotAuthRedirectService
{
    private readonly NavigationManager _navigation;
    private readonly JobPilotOptions _options;

    public JobPilotAuthRedirectService(NavigationManager navigation, JobPilotOptions options)
    {
        _navigation = navigation;
        _options = options;
    }

    /// <summary>
    /// Checks the HTTP response for 401 status and redirects to login if needed.
    /// Returns true if a redirect was triggered (caller should stop processing).
    /// </summary>
    public bool HandleUnauthorized(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized &&
            _options.Authentication.Mode != JobPilotAuthenticationMode.None)
        {
            _navigation.NavigateTo($"{_options.RoutePath.TrimEnd('/')}/login?error=Session expired", forceLoad: true);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Redirects to login with optional error message.
    /// </summary>
    public void RedirectToLogin(string? error = null)
    {
        var loginPath = $"{_options.RoutePath.TrimEnd('/')}/login";
        if (!string.IsNullOrWhiteSpace(error))
        {
            loginPath += $"?error={Uri.EscapeDataString(error)}";
        }

        _navigation.NavigateTo(loginPath, forceLoad: true);
    }
}

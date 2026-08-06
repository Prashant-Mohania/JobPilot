using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using JobPilot.Abstractions.Models;
using JobPilot.Core.Configuration;
using JobPilot.Web.Components;
using JobPilot.Web.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TickerQ.DependencyInjection;

namespace JobPilot.Web.Extensions;

public static class JobPilotAppExtensions
{
    /// <summary>
    /// Unified entry point to enable all JobPilot middleware and map its endpoints.
    /// Includes PathBase, TickerQ engine, Authentication, and Dashboard UI.
    /// </summary>
    public static WebApplication UseJobPilot(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<JobPilotOptions>>().Value;

        // 1. Path Base
        if (!string.IsNullOrWhiteSpace(options.RoutePath))
        {
            app.UsePathBase(options.RoutePath);
        }

        // 2. TickerQ Middleware
        app.UseTickerQ();

        // 3. Standard Web Middleware
        app.UseStaticFiles();
        app.UseAntiforgery();
        app.UseAuthentication();
        app.UseAuthorization();

        // 4. Map Dashboard & APIs
        app.MapJobPilot();

        return app;
    }

    public static IEndpointRouteBuilder MapJobPilot(this IEndpointRouteBuilder endpoints, string apiPrefix = "/api/jobpilot")
    {
        var options = endpoints.ServiceProvider.GetRequiredService<JobPilotOptions>();
        endpoints.MapJobPilotEndpoints();
        endpoints.MapJobPilotApi(apiPrefix);
        
        var renderBuilder = endpoints.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        if (options.AdditionalAssemblies != null && options.AdditionalAssemblies.Count > 0)
        {
            renderBuilder.AddAdditionalAssemblies(options.AdditionalAssemblies.ToArray());
        }

        return endpoints;
    }

    private static IEndpointRouteBuilder MapJobPilotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<JobPilotOptions>();
        var authBasePath = "auth";

        endpoints.MapPost($"{authBasePath}/login", async (HttpContext context, JobPilotOptions opt, IHttpClientFactory clientFactory) =>
        {
            if (opt.Authentication.Mode is JobPilotAuthenticationMode.None or JobPilotAuthenticationMode.AzureEntraId)
            {
                return Results.Redirect($"{opt.RoutePath.TrimEnd('/')}/");
            }

            var form = await context.Request.ReadFormAsync();
            var username = form["Username"].ToString();
            var password = form["Password"].ToString();

            bool isValid = false;
            DateTimeOffset? expiresUtc = null;
            List<Claim> claims = [new Claim(ClaimTypes.Name, username), new Claim(ClaimTypes.Role, "Administrator")];

            if (opt.Authentication.Mode == JobPilotAuthenticationMode.RemoteEndpoint && !string.IsNullOrWhiteSpace(opt.Authentication.RemoteEndpoint.LoginUrl))
            {
                var client = clientFactory.CreateClient();
                var result = await AuthenticateAgainstRemoteEndpointAsync(client, opt.Authentication.RemoteEndpoint, username, password);
                isValid = result.IsValid;
                claims = result.Claims;
                expiresUtc = result.ExpiresUtc;

                if (isValid)
                {
                    var userStore = context.RequestServices.GetService<JobPilot.Core.Security.IJobPilotUserStore>();
                    if (userStore != null)
                    {
                        var localUser = await userStore.GetUserByUsernameAsync(username);
                        if (localUser != null && !localUser.IsPortalAccessEnabled)
                        {
                            isValid = false;
                        }
                    }
                }
            }
            else if (opt.Authentication.Mode == JobPilotAuthenticationMode.Basic)
            {
                var userStore = context.RequestServices.GetService<JobPilot.Core.Security.IJobPilotUserStore>();
                if (userStore != null)
                {
                    var validatedUser = await userStore.ValidateUserAsync(username, password);
                    if (validatedUser != null && validatedUser.IsPortalAccessEnabled)
                    {
                        isValid = true;
                        claims = new List<Claim>
                        {
                            new(ClaimTypes.NameIdentifier, validatedUser.Username),
                            new(ClaimTypes.Name, string.IsNullOrWhiteSpace(validatedUser.DisplayName) ? validatedUser.Username : validatedUser.DisplayName),
                            new(ClaimTypes.Email, validatedUser.Email ?? string.Empty),
                            new(ClaimTypes.Role, validatedUser.Role.ToString())
                        };
                        foreach (var grpId in validatedUser.AllowedJobGroupIds ?? new List<string>())
                        {
                            claims.Add(new Claim("AllowedJobGroup", grpId));
                        }
                    }
                }

                if (!isValid)
                {
                    isValid = username == opt.Authentication.Basic.Username && password == opt.Authentication.Basic.Password;
                }
            }
            else if (opt.Authentication.Mode == JobPilotAuthenticationMode.ActiveDirectoryLdap)
            {
                var adService = context.RequestServices.GetRequiredService<JobPilot.Core.Security.ActiveDirectoryLdapService>();
                isValid = await adService.ValidateWindowsDomainCredentialsAsync(username, password);
                if (isValid)
                {
                    claims = new List<Claim>
                    {
                        new(ClaimTypes.Name, username),
                        new(ClaimTypes.Role, "Administrator")
                    };
                }
            }

            if (isValid)
            {
                await PopulateUserRoleAndPermissionClaimsAsync(context.RequestServices, username, claims);

                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                var properties = new AuthenticationProperties();
                if (expiresUtc.HasValue)
                {
                    properties.ExpiresUtc = expiresUtc;
                    claimsIdentity.AddClaim(new Claim("jobpilot_session_expires_utc", expiresUtc.Value.ToString("O")));
                }

                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(claimsIdentity), properties);
                return Results.Redirect($"{opt.RoutePath.TrimEnd('/')}/");
            }

            return Results.Redirect($"{opt.RoutePath.TrimEnd('/')}/login?error=Invalid credentials");
        }).AllowAnonymous();

        endpoints.MapGet($"{authBasePath}/challenge", async (HttpContext context, JobPilotOptions opt) =>
        {
            if (opt.Authentication.Mode != JobPilotAuthenticationMode.AzureEntraId)
            {
                return Results.Redirect($"{opt.RoutePath.TrimEnd('/')}/login");
            }

            await context.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = opt.RoutePath });
            return Results.Empty;
        }).AllowAnonymous();

        endpoints.MapGet($"{authBasePath}/logout", async (HttpContext context, JobPilotOptions opt) =>
        {
            if (opt.Authentication.Mode == JobPilotAuthenticationMode.None)
            {
                return Results.Redirect(opt.RoutePath);
            }

            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            if (opt.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId)
            {
                await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties
                {
                    RedirectUri = $"{opt.RoutePath.TrimEnd('/')}/login"
                });
                return Results.Empty;
            }

            return Results.Redirect($"{opt.RoutePath.TrimEnd('/')}/login");
        }).AllowAnonymous();

        return endpoints;
    }

    private static async Task PopulateUserRoleAndPermissionClaimsAsync(
        IServiceProvider services, 
        string username, 
        List<Claim> claims)
    {
        var userStore = services.GetService<JobPilot.Core.Security.IJobPilotUserStore>();
        var roleStore = services.GetService<JobPilot.Core.Security.IJobPilotRoleStore>();

        if (userStore != null)
        {
            var localUser = await userStore.GetUserByUsernameAsync(username);
            if (localUser != null)
            {
                // Clean existing roles and permission claims
                claims.RemoveAll(c => c.Type == ClaimTypes.Role || c.Type == "role" || 
                                      c.Type == "Permission" || c.Type == "permission" ||
                                      c.Type == "AllowedJobGroup" || c.Type == "job_group");

                // Add standard claims
                claims.Add(new Claim(ClaimTypes.Role, localUser.RoleName ?? localUser.Role.ToString()));

                foreach (var grpId in localUser.AllowedJobGroupIds ?? new List<string>())
                {
                    claims.Add(new Claim("AllowedJobGroup", grpId));
                }

                // Retrieve permission rules from dynamic roles
                JobPilotRoleDefinition? dbRole = null;
                if (roleStore != null)
                {
                    if (!string.IsNullOrEmpty(localUser.RoleId))
                    {
                        dbRole = await roleStore.GetRoleByIdAsync(localUser.RoleId);
                    }

                    if (dbRole == null && !string.IsNullOrEmpty(localUser.RoleName))
                    {
                        var allRoles = await roleStore.GetAllRolesAsync();
                        dbRole = allRoles.FirstOrDefault(r => string.Equals(r.Name, localUser.RoleName, StringComparison.OrdinalIgnoreCase));
                    }
                }

                if (dbRole != null)
                {
                    var firstRule = dbRole.ResourcePermissions?.FirstOrDefault();
                    if (firstRule != null && firstRule.AllowedActions != null)
                    {
                        foreach (var act in firstRule.AllowedActions)
                        {
                            claims.Add(new Claim("Permission", act.ToString()));
                        }
                    }
                }
                else
                {
                    // Fallback to static permissions based on JobPilotUserRole enum
                    if (localUser.Role == JobPilotUserRole.Admin)
                    {
                        foreach (JobPilotAction act in Enum.GetValues(typeof(JobPilotAction)))
                        {
                            claims.Add(new Claim("Permission", act.ToString()));
                        }
                    }
                    else if (localUser.Role == JobPilotUserRole.Manager)
                    {
                        claims.Add(new Claim("Permission", JobPilotAction.View.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.Trigger.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.PauseToggle.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.CancelStop.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.CreateEdit.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.Delete.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.ControlHost.ToString()));
                    }
                    else if (localUser.Role == JobPilotUserRole.Operator)
                    {
                        claims.Add(new Claim("Permission", JobPilotAction.View.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.Trigger.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.PauseToggle.ToString()));
                        claims.Add(new Claim("Permission", JobPilotAction.CancelStop.ToString()));
                    }
                    else
                    {
                        claims.Add(new Claim("Permission", JobPilotAction.View.ToString()));
                    }
                }
            }
        }
    }

    #region Remote Auth Helpers
    private sealed record RemoteAuthenticationResult(bool IsValid, List<Claim> Claims, DateTimeOffset? ExpiresUtc);

    private static async Task<RemoteAuthenticationResult> AuthenticateAgainstRemoteEndpointAsync(HttpClient client, RemoteEndpointAuthenticationOptions options, string username, string password)
    {
        using var request = new HttpRequestMessage(new HttpMethod(options.HttpMethod), options.LoginUrl);
        foreach (var header in options.Headers) request.Headers.TryAddWithoutValidation(header.Key, ReplaceTokens(header.Value, username, password));

        var payload = new JsonObject { [options.UsernameField] = username, [options.PasswordField] = password };
        foreach (var pair in options.Body) payload[pair.Key] = ReplaceTokens(pair.Value, username, password);

        request.Content = JsonContent.Create(payload);
        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return new RemoteAuthenticationResult(false, [], null);

        JsonNode? json = null;
        try { json = await response.Content.ReadFromJsonAsync<JsonNode>(); } catch { }

        if (!IsSuccessfulResponse(json, options.SuccessJsonPath)) return new RemoteAuthenticationResult(false, [], null);

        return new RemoteAuthenticationResult(true, BuildClaims(json, options, username), ResolveSessionExpiry(json, options));
    }

    private static bool IsSuccessfulResponse(JsonNode? json, string? successJsonPath)
    {
        if (string.IsNullOrWhiteSpace(successJsonPath)) return true;
        var value = GetJsonValue(json, successJsonPath);
        return value?.ToLowerInvariant() switch { "true" => true, "1" => true, "success" => true, "ok" => true, { Length: > 0 } => true, _ => false };
    }

    private static List<Claim> BuildClaims(JsonNode? json, RemoteEndpointAuthenticationOptions options, string fallbackUserName)
    {
        var principalName = GetJsonValue(json, options.PrincipalNameJsonPath) ?? fallbackUserName;
        var claims = new List<Claim> { new(ClaimTypes.Name, principalName) };

        var displayName = GetJsonValue(json, options.DisplayNameJsonPath);
        if (!string.IsNullOrWhiteSpace(displayName)) { claims.Add(new Claim("display_name", displayName)); claims.Add(new Claim(ClaimTypes.GivenName, displayName)); }

        var email = GetJsonValue(json, options.EmailJsonPath);
        if (!string.IsNullOrWhiteSpace(email)) claims.Add(new Claim(ClaimTypes.Email, email));

        var roles = GetJsonArrayValues(json, options.RolesJsonPath).ToList();
        if (roles.Count == 0 && !string.IsNullOrWhiteSpace(options.DefaultRole)) roles.Add(options.DefaultRole);

        foreach (var role in roles.Distinct(StringComparer.OrdinalIgnoreCase)) claims.Add(new Claim(ClaimTypes.Role, role));
        return claims;
    }

    private static string? GetJsonValue(JsonNode? json, string? path)
    {
        if (json is null || string.IsNullOrWhiteSpace(path)) return null;
        var current = json;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = current?[segment];
            if (current is null) return null;
        }
        return current switch { JsonValue value => value.ToString(), _ => current.ToJsonString() };
    }

    private static IEnumerable<string> GetJsonArrayValues(JsonNode? json, string? path)
    {
        if (json is null || string.IsNullOrWhiteSpace(path)) return [];
        var current = json;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = current?[segment];
            if (current is null) return [];
        }
        if (current is JsonArray array) return array.Select(item => item?.ToString()).Where(value => !string.IsNullOrWhiteSpace(value))!.Cast<string>();
        var single = current.ToString();
        return string.IsNullOrWhiteSpace(single) ? [] : [single];
    }

    private static string ReplaceTokens(string value, string username, string password) => value.Replace("{username}", username, StringComparison.OrdinalIgnoreCase).Replace("{password}", password, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? ResolveSessionExpiry(JsonNode? json, RemoteEndpointAuthenticationOptions options)
    {
        var explicitExpiry = GetJsonValue(json, options.SessionExpiresAtJsonPath);
        if (!string.IsNullOrWhiteSpace(explicitExpiry))
        {
            if (DateTimeOffset.TryParse(explicitExpiry, out var parsed)) return parsed;
            if (long.TryParse(explicitExpiry, out var unix)) return DateTimeOffset.FromUnixTimeSeconds(unix);
        }
        var ttl = GetJsonValue(json, options.SessionTtlMinutesJsonPath);
        if (int.TryParse(ttl, out var minutes)) return DateTimeOffset.UtcNow.AddMinutes(minutes);
        return TryReadJwtExpiry(GetJsonValue(json, options.AccessTokenJsonPath));
    }

    private static DateTimeOffset? TryReadJwtExpiry(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Convert.FromBase64String(payload));
            var exp = GetJsonValue(json, "exp");
            return long.TryParse(exp, out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
        }
        catch { return null; }
    }
    #endregion
}

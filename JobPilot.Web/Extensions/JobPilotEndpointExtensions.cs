using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using JobPilot.Core.Configuration;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http;
using System.Net.Http.Json;

namespace JobPilot.Web.Extensions;

public static class JobPilotEndpointExtensions
{
    public static IEndpointRouteBuilder MapJobPilotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<JobPilotOptions>();
        var authBasePath = $"{options.RoutePath.TrimEnd('/')}/auth";

        endpoints.MapPost($"{authBasePath}/login", async (HttpContext context, JobPilotOptions options, IHttpClientFactory clientFactory) =>
        {
            if (options.Authentication.Mode is JobPilotAuthenticationMode.None or JobPilotAuthenticationMode.AzureEntraId)
            {
                return Results.Redirect($"{options.RoutePath.TrimEnd('/')}/");
            }

            var form = await context.Request.ReadFormAsync();
            var username = form["Username"].ToString();
            var password = form["Password"].ToString();

            bool isValid = false;
            DateTimeOffset? expiresUtc = null;
            List<Claim> claims =
            [
                new Claim(ClaimTypes.Name, username),
                new Claim(ClaimTypes.Role, "Administrator")
            ];

            if (options.Authentication.Mode == JobPilotAuthenticationMode.RemoteEndpoint &&
                !string.IsNullOrWhiteSpace(options.Authentication.RemoteEndpoint.LoginUrl))
            {
                var client = clientFactory.CreateClient();
                var result = await AuthenticateAgainstRemoteEndpointAsync(client, options.Authentication.RemoteEndpoint, username, password);
                isValid = result.IsValid;
                claims = result.Claims;
                expiresUtc = result.ExpiresUtc;
            }
            else if (options.Authentication.Mode == JobPilotAuthenticationMode.Basic)
            {
                isValid = username == options.Authentication.Basic.Username &&
                          password == options.Authentication.Basic.Password;
            }

            if (isValid)
            {
                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                var properties = new AuthenticationProperties();
                if (expiresUtc.HasValue)
                {
                    properties.ExpiresUtc = expiresUtc;
                    claimsIdentity.AddClaim(new Claim("jobpilot_session_expires_utc", expiresUtc.Value.ToString("O")));
                }

                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(claimsIdentity), properties);
                return Results.Redirect($"{options.RoutePath.TrimEnd('/')}/");
            }

            return Results.Redirect($"{options.RoutePath.TrimEnd('/')}/login?error=Invalid credentials");
        }).AllowAnonymous();

        endpoints.MapGet($"{authBasePath}/challenge", async (HttpContext context, JobPilotOptions options) =>
        {
            if (options.Authentication.Mode != JobPilotAuthenticationMode.AzureEntraId)
            {
                return Results.Redirect($"{options.RoutePath.TrimEnd('/')}/login");
            }

            await context.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties
            {
                RedirectUri = options.RoutePath
            });

            return Results.Empty;
        }).AllowAnonymous();

        endpoints.MapGet($"{authBasePath}/logout", async (HttpContext context, JobPilotOptions options) =>
        {
            if (options.Authentication.Mode == JobPilotAuthenticationMode.None)
            {
                return Results.Redirect(options.RoutePath);
            }

            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            if (options.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId)
            {
                await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties
                {
                    RedirectUri = $"{options.RoutePath.TrimEnd('/')}/login"
                });
                return Results.Empty;
            }

            return Results.Redirect($"{options.RoutePath.TrimEnd('/')}/login");
        }).AllowAnonymous();

        return endpoints;
    }

    private sealed record RemoteAuthenticationResult(bool IsValid, List<Claim> Claims, DateTimeOffset? ExpiresUtc);

    private static async Task<RemoteAuthenticationResult> AuthenticateAgainstRemoteEndpointAsync(
        HttpClient client,
        RemoteEndpointAuthenticationOptions options,
        string username,
        string password)
    {
        using var request = new HttpRequestMessage(new HttpMethod(options.HttpMethod), options.LoginUrl);

        foreach (var header in options.Headers)
        {
            request.Headers.TryAddWithoutValidation(header.Key, ReplaceTokens(header.Value, username, password));
        }

        var payload = new JsonObject
        {
            [options.UsernameField] = username,
            [options.PasswordField] = password
        };

        foreach (var pair in options.Body)
        {
            payload[pair.Key] = ReplaceTokens(pair.Value, username, password);
        }

        request.Content = JsonContent.Create(payload);

        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            return new RemoteAuthenticationResult(false, [], null);
        }

        JsonNode? json = null;
        try
        {
            json = await response.Content.ReadFromJsonAsync<JsonNode>();
        }
        catch (JsonException)
        {
        }

        if (!IsSuccessfulResponse(json, options.SuccessJsonPath))
        {
            return new RemoteAuthenticationResult(false, [], null);
        }

        return new RemoteAuthenticationResult(
            true,
            BuildClaims(json, options, username),
            ResolveSessionExpiry(json, options));
    }

    private static bool IsSuccessfulResponse(JsonNode? json, string? successJsonPath)
    {
        if (string.IsNullOrWhiteSpace(successJsonPath))
        {
            return true;
        }

        var value = GetJsonValue(json, successJsonPath);
        return value?.ToLowerInvariant() switch
        {
            "true" => true,
            "1" => true,
            "success" => true,
            "ok" => true,
            { Length: > 0 } => true,
            _ => false
        };
    }

    private static List<Claim> BuildClaims(JsonNode? json, RemoteEndpointAuthenticationOptions options, string fallbackUserName)
    {
        var principalName = GetJsonValue(json, options.PrincipalNameJsonPath) ?? fallbackUserName;
        var displayName = GetJsonValue(json, options.DisplayNameJsonPath);
        var email = GetJsonValue(json, options.EmailJsonPath);

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, principalName)
        };

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            claims.Add(new Claim("display_name", displayName));
            claims.Add(new Claim(ClaimTypes.GivenName, displayName));
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new Claim(ClaimTypes.Email, email));
        }

        var roles = GetJsonArrayValues(json, options.RolesJsonPath).ToList();
        if (roles.Count == 0 && !string.IsNullOrWhiteSpace(options.DefaultRole))
        {
            roles.Add(options.DefaultRole);
        }

        foreach (var role in roles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        return claims;
    }

    private static string? GetJsonValue(JsonNode? json, string? path)
    {
        if (json is null || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var current = json;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = current?[segment];
            if (current is null)
            {
                return null;
            }
        }

        return current switch
        {
            JsonValue value => value.ToString(),
            _ => current.ToJsonString()
        };
    }

    private static IEnumerable<string> GetJsonArrayValues(JsonNode? json, string? path)
    {
        if (json is null || string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        var current = json;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = current?[segment];
            if (current is null)
            {
                return [];
            }
        }

        if (current is JsonArray array)
        {
            return array
                .Select(item => item?.ToString())
                .Where(value => !string.IsNullOrWhiteSpace(value))!
                .Cast<string>();
        }

        var single = current.ToString();
        return string.IsNullOrWhiteSpace(single) ? [] : [single];
    }

    private static string ReplaceTokens(string value, string username, string password) =>
        value
            .Replace("{username}", username, StringComparison.OrdinalIgnoreCase)
            .Replace("{password}", password, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? ResolveSessionExpiry(JsonNode? json, RemoteEndpointAuthenticationOptions options)
    {
        var explicitExpiry = GetJsonValue(json, options.SessionExpiresAtJsonPath);
        if (!string.IsNullOrWhiteSpace(explicitExpiry))
        {
            if (DateTimeOffset.TryParse(explicitExpiry, out var parsedDateTime))
            {
                return parsedDateTime;
            }

            if (long.TryParse(explicitExpiry, out var unixSeconds))
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
        }

        var ttlMinutes = GetJsonValue(json, options.SessionTtlMinutesJsonPath);
        if (int.TryParse(ttlMinutes, out var minutes))
        {
            return DateTimeOffset.UtcNow.AddMinutes(minutes);
        }

        var accessToken = GetJsonValue(json, options.AccessTokenJsonPath);
        return TryReadJwtExpiry(accessToken);
    }

    private static DateTimeOffset? TryReadJwtExpiry(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1]
                .Replace('-', '+')
                .Replace('_', '/');

            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Convert.FromBase64String(payload));
            var exp = GetJsonValue(json, "exp");
            return long.TryParse(exp, out var unixSeconds)
                ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds)
                : null;
        }
        catch
        {
            return null;
        }
    }
}

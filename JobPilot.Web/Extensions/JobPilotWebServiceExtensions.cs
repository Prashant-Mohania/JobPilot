using JobPilot.Core.Configuration;
using JobPilot.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace JobPilot.Web.Extensions;

public static class JobPilotWebServiceExtensions
{
    public static IServiceCollection AddJobPilotWeb(this IServiceCollection services, JobPilotOptions options)
    {
        services.AddFluentUIComponents();
        services.AddSingleton<JobPilotLiveMonitorService>();
        services.AddHostedService(provider => provider.GetRequiredService<JobPilotLiveMonitorService>());
        services.AddScoped<JobPilotTimeService>();
        services.AddScoped<JobPilotAuthRedirectService>();

        var loginPath = $"{options.RoutePath.TrimEnd('/')}/login";

        var authenticationBuilder = services.AddAuthentication(authenticationOptions =>
        {
            authenticationOptions.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            authenticationOptions.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            authenticationOptions.DefaultChallengeScheme = options.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId
                ? OpenIdConnectDefaults.AuthenticationScheme
                : CookieAuthenticationDefaults.AuthenticationScheme;
        });

        authenticationBuilder
            .AddCookie(options =>
            {
                options.LoginPath = loginPath;
                options.AccessDeniedPath = loginPath;
                options.Cookie.Name = "JobPilot.Auth";
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.SlidingExpiration = false;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = context =>
                    {
                        var expiryClaim = context.Principal?.FindFirst("jobpilot_session_expires_utc")?.Value;
                        if (DateTimeOffset.TryParse(expiryClaim, out var expiresUtc) && expiresUtc <= DateTimeOffset.UtcNow)
                        {
                            context.RejectPrincipal();
                        }

                        return Task.CompletedTask;
                    }
                };
            });

        if (options.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId)
        {
            var entra = options.Authentication.AzureEntraId;
            authenticationBuilder.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidcOptions =>
            {
                oidcOptions.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                oidcOptions.Authority = $"{entra.Instance.TrimEnd('/')}/{entra.TenantId}/v2.0";
                oidcOptions.ClientId = entra.ClientId;
                oidcOptions.ClientSecret = entra.ClientSecret;
                oidcOptions.CallbackPath = entra.CallbackPath;
                oidcOptions.SignedOutCallbackPath = entra.SignedOutCallbackPath;
                oidcOptions.ResponseType = OpenIdConnectResponseType.Code;
                oidcOptions.SaveTokens = true;
                oidcOptions.GetClaimsFromUserInfoEndpoint = true;
                oidcOptions.Scope.Clear();

                foreach (var scope in entra.Scopes.Where(scope => !string.IsNullOrWhiteSpace(scope)))
                {
                    oidcOptions.Scope.Add(scope);
                }
            });
        }

        services.AddAuthorization();
        services.AddHttpContextAccessor();
        services.AddHttpClient();

        return services;
    }

    public static IServiceCollection AddJobPilotWeb(this IServiceCollection services, Action<JobPilotOptions>? configureOptions = null)
    {
        var options = new JobPilotOptions();
        configureOptions?.Invoke(options);
        return services.AddJobPilotWeb(options);
    }
}

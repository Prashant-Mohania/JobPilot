using JobPilot.Core.Configuration;
using JobPilot.Core.Extensions;
using JobPilot.TickerQ.Extensions;
using JobPilot.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.FluentUI.AspNetCore.Components;
using TickerQ.DependencyInjection;

namespace JobPilot.Web.Extensions;

public static class JobPilotServiceExtensions
{
    /// <summary>
    /// Unified entry point to add all JobPilot services, including Dashboard UI and TickerQ integration.
    /// </summary>
    public static IServiceCollection AddJobPilot(this IServiceCollection services, IConfiguration configuration, Action<IServiceCollection>? configureTickerQ = null)
    {
        // 1. Add Razor Components support
        services.AddRazorComponents()
            .AddInteractiveServerComponents();

        services.AddCascadingAuthenticationState();

        // 2. Load Options
        var options = new JobPilotOptions();
        configuration.GetSection("JobPilot").Bind(options);
        services.Configure<JobPilotOptions>(configuration.GetSection("JobPilot"));

        // 3. Register Core & Web Services
        services.AddJobPilot(options);
        services.AddJobPilotWebInternal(options);

        // 4. Register TickerQ Integration
        services.AddJobPilotTickerQ<global::TickerQ.Utilities.Entities.TimeTickerEntity, global::TickerQ.Utilities.Entities.CronTickerEntity>();

        // 5. Configure TickerQ if requested
        configureTickerQ?.Invoke(services);

        return services;
    }

    public static IServiceCollection AddJobPilotDashboard(this IServiceCollection services, IConfiguration configuration)
    {
        var options = new JobPilotOptions();
        configuration.GetSection("JobPilot").Bind(options);
        services.Configure<JobPilotOptions>(configuration.GetSection("JobPilot"));

        services.AddJobPilot(options);
        services.AddJobPilotWebInternal(options);
        return services;
    }

    private static IServiceCollection AddJobPilotWebInternal(this IServiceCollection services, JobPilotOptions options)
    {
        services.AddFluentUIComponents();
        services.AddSingleton<JobPilotLiveMonitorService>();
        services.AddHostedService(provider => provider.GetRequiredService<JobPilotLiveMonitorService>());
        services.AddScoped<JobPilotTimeService>();
        services.AddScoped<JobPilotAuthRedirectService>();
        services.AddScoped<JobPilot.Core.Security.JobPilotRbacEvaluator>();
        services.AddScoped<JobPilot.Core.Security.ActiveDirectoryLdapService>();
        services.AddDbContext<JobPilot.Core.Security.JobPilotDbContext>(dbOptions =>
        {
            var provider = options.DatabaseProvider;
            var connectionString = options.ConnectionString;

            if (string.Equals(provider, "SqlServer", System.StringComparison.OrdinalIgnoreCase))
            {
                dbOptions.UseSqlServer(connectionString);
            }
            else if (string.Equals(provider, "PostgreSQL", System.StringComparison.OrdinalIgnoreCase) || 
                     string.Equals(provider, "Postgres", System.StringComparison.OrdinalIgnoreCase))
            {
                dbOptions.UseNpgsql(connectionString);
            }
            else
            {
                dbOptions.UseSqlite(connectionString);
            }
        });

        services.AddScoped<JobPilot.Core.Security.IJobPilotUserStore, JobPilot.Core.Security.DbJobPilotUserStore>();
        services.AddScoped<JobPilot.Core.Security.IJobPilotRoleStore, JobPilot.Core.Security.DbJobPilotRoleStore>();
        services.AddScoped<JobPilot.Core.Security.IJobGroupStore, JobPilot.Core.Security.DbJobGroupStore>();
        services.AddScoped<JobPilot.Core.Security.IJobPilotApiKeyStore, JobPilot.Core.Security.DbJobPilotApiKeyStore>();
        services.AddHostedService<JobPilot.Core.Services.JobGroupAutoRegistrationService>();

        var loginPath = $"{options.RoutePath.TrimEnd('/')}/login";

        var authenticationBuilder = services.AddAuthentication(auth =>
        {
            auth.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            auth.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            auth.DefaultChallengeScheme = options.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId
                ? OpenIdConnectDefaults.AuthenticationScheme
                : CookieAuthenticationDefaults.AuthenticationScheme;
        });

        authenticationBuilder.AddCookie(cookie =>
        {
            cookie.LoginPath = loginPath;
            cookie.AccessDeniedPath = loginPath;
            cookie.Cookie.Name = "JobPilot.Auth";
            cookie.ExpireTimeSpan = TimeSpan.FromDays(7);
        });

        if (options.Authentication.Mode == JobPilotAuthenticationMode.AzureEntraId)
        {
            var entra = options.Authentication.AzureEntraId;
            authenticationBuilder.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidc =>
            {
                oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                oidc.Authority = $"{entra.Instance.TrimEnd('/')}/{entra.TenantId}/v2.0";
                oidc.ClientId = entra.ClientId;
                oidc.ClientSecret = entra.ClientSecret;
                oidc.ResponseType = OpenIdConnectResponseType.Code;
                oidc.SaveTokens = true;
            });
        }

        services.AddAuthorization();
        services.AddHttpContextAccessor();
        services.AddHttpClient();

        return services;
    }
}

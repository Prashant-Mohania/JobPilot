using JobPilot.Access;
using JobPilot.Options;
using JobPilot.Web.Api;
using JobPilot.Web.Auth;
using JobPilot.Web.Components;
using JobPilot.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot;

public static class JobPilotWebExtensions
{
    /// <summary>
    /// Adds the JobPilot dashboard and REST API. Chain a storage (<c>UseSqliteStorage</c> and friends)
    /// and a provider (<c>AddOpenTickerProvider</c>), then call <c>app.UseJobPilot()</c>.
    /// Options are read from the <c>JobPilot</c> configuration section.
    /// </summary>
    public static JobPilotBuilder AddJobPilot(this IServiceCollection services, IConfiguration configuration, Action<JobPilotOptions>? configure = null)
    {
        var section = configuration.GetSection(JobPilotOptions.SectionName);
        var options = new JobPilotOptions();
        section.Bind(options);
        configure?.Invoke(options);

        services.AddOptions<JobPilotOptions>().Bind(section).Configure(o => configure?.Invoke(o));

        var builder = services.AddJobPilotCore();
        services.AddHttpContextAccessor();
        services.AddScoped<IJobPilotPrincipalAccessor, JobPilotPrincipalAccessor>();
        services.AddJobPilotAuthentication(options);
        services.AddCascadingAuthenticationState();
        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddAntiforgery();

        services.AddScoped<ToastService>();
        services.AddScoped<UserClock>();
        services.AddScoped<ThemeService>();
        return builder;
    }

    /// <summary>
    /// Mounts the dashboard, sign-in pages and REST API under <c>JobPilot:RoutePath</c> (default <c>/jobpilot</c>)
    /// in their own branch, so they don't affect the host's other routes or authentication.
    /// </summary>
    public static IApplicationBuilder UseJobPilot(this IApplicationBuilder app)
    {
        var options = app.ApplicationServices.GetRequiredService<IOptions<JobPilotOptions>>().Value;
        WarnIfBlazorScriptIsMissing(app.ApplicationServices);

        app.Map(options.NormalizedRoutePath, branch =>
        {
            branch.UseStaticFiles();
            branch.UseRouting();
            branch.Use(async (context, next) =>
            {
                var result = await context.AuthenticateAsync(JobPilotAuth.Scheme);
                if (result.Succeeded)
                {
                    context.User = result.Principal!;
                }

                await next(context);
            });
            branch.UseAuthorization();
            branch.UseAntiforgery();
            branch.UseEndpoints(endpoints =>
            {
                endpoints.MapJobPilotApi();
                endpoints.MapAuthEndpoints();

                var components = endpoints.MapRazorComponents<App>().AddInteractiveServerRenderMode();
                if (options.AdditionalAssemblies.Count > 0)
                {
                    components.AddAdditionalAssemblies(options.AdditionalAssemblies.ToArray());
                }

                if (!string.IsNullOrWhiteSpace(options.Authentication.HostAuthorizationPolicy))
                {
                    components.RequireAuthorization(options.Authentication.HostAuthorizationPolicy);
                }
            });
        });

        return app;
    }

    /// <summary>
    /// From .NET 10 on, Blazor's script is a static file of the host, and the SDK leaves it out of apps that have
    /// no <c>.razor</c> files of their own. The dashboard would then load as a blank page with nothing in the log.
    /// </summary>
    private static void WarnIfBlazorScriptIsMissing(IServiceProvider services)
    {
#if NET10_0_OR_GREATER
        var files = services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
        if (!files.GetFileInfo("_framework/blazor.web.js").Exists)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger("JobPilot").LogError(
                "The JobPilot dashboard will stay blank because this app has no _framework/blazor.web.js. "
                + "Add <RequiresAspNetWebAssets>true</RequiresAspNetWebAssets> to the app's project file and rebuild.");
        }
#endif
    }

    private static void MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/auth/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            await context.SignOutAsync(JobPilotAuth.CookieScheme);
            return Results.Redirect(context.Request.PathBase + "/login?signedOut=1");
        });

        endpoints.MapGet("/auth/entra", (HttpContext context, IOptions<JobPilotOptions> options) =>
        {
            if (!options.Value.Authentication.EntraId.Enabled)
            {
                return Results.Redirect(context.Request.PathBase + "/login");
            }

            return Results.Challenge(new AuthenticationProperties { RedirectUri = context.Request.PathBase + "/" },
                new[] { JobPilotAuth.EntraIdScheme });
        });
    }
}

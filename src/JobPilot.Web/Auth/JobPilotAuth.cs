using System.Security.Claims;
using System.Text.Encodings.Web;
using JobPilot.Access;
using JobPilot.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace JobPilot.Web.Auth;

/// <summary>
/// JobPilot's own authentication schemes and policies. They are named, never the host's defaults,
/// so JobPilot doesn't change how the rest of the host app signs people in.
/// </summary>
public static class JobPilotAuth
{
    public const string Scheme = "JobPilot";
    public const string CookieScheme = "JobPilot.Cookies";
    public const string ApiKeyScheme = "JobPilot.ApiKey";
    public const string EntraIdScheme = "JobPilot.EntraId";
    public const string ApiKeyHeader = "X-JobPilot-ApiKey";

    /// <summary>Any signed-in person or API key that JobPilot still recognises.</summary>
    public const string Policy = "JobPilot";

    /// <summary>People whose role can manage access (admins).</summary>
    public const string AdminPolicy = "JobPilot.Admin";

    /// <summary>Like <see cref="Policy"/>, but also allows sessions that still have to replace a temporary password.</summary>
    public const string AccountPolicy = "JobPilot.Account";

    internal const string MustChangePasswordClaim = "jp:mustchange";

    internal static void AddJobPilotAuthentication(this IServiceCollection services, JobPilotOptions options)
    {
        var auth = services.AddAuthentication();

        auth.AddPolicyScheme(Scheme, "JobPilot", o =>
        {
            o.ForwardDefaultSelector = ctx => ctx.Request.Headers.ContainsKey(ApiKeyHeader) ? ApiKeyScheme : CookieScheme;
        });

        auth.AddCookie(CookieScheme, o =>
        {
            o.Cookie.Name = "JobPilot.Session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.Cookie.Path = options.NormalizedRoutePath;
            o.ExpireTimeSpan = options.Authentication.SessionLifetime;
            o.SlidingExpiration = true;
            o.LoginPath = "/login";
            o.LogoutPath = "/auth/logout";
            o.AccessDeniedPath = "/denied";
            o.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = ValidateSessionAsync,
                OnRedirectToLogin = ctx => ApiAwareRedirect(ctx, StatusCodes.Status401Unauthorized),
                OnRedirectToAccessDenied = ctx => ApiAwareRedirect(ctx, StatusCodes.Status403Forbidden)
            };
        });

        auth.AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyScheme, _ => { });

        var entra = options.Authentication.EntraId;
        if (entra.Enabled)
        {
            auth.AddOpenIdConnect(EntraIdScheme, o =>
            {
                o.Authority = $"{entra.Instance.TrimEnd('/')}/{entra.TenantId}/v2.0";
                o.ClientId = entra.ClientId;
                o.ClientSecret = entra.ClientSecret;
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.CallbackPath = entra.CallbackPath;
                o.SignedOutCallbackPath = "/signout-callback-oidc";
                o.SignInScheme = CookieScheme;
                o.SaveTokens = false;
                o.Scope.Clear();
                o.Scope.Add("openid");
                o.Scope.Add("profile");
                o.Scope.Add("email");
                o.Events = new OpenIdConnectEvents
                {
                    OnTokenValidated = OnEntraTokenValidatedAsync,
                    OnRemoteFailure = ctx =>
                    {
                        ctx.HandleResponse();
                        ctx.Response.Redirect(ctx.Request.PathBase + "/login?error=sso");
                        return Task.CompletedTask;
                    }
                };
            });
        }

        services.AddAuthorization(o =>
        {
            o.AddPolicy(Policy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .AddRequirements(new JobPilotAccessRequirement(adminOnly: false)));
            o.AddPolicy(AdminPolicy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .AddRequirements(new JobPilotAccessRequirement(adminOnly: true)));
            o.AddPolicy(AccountPolicy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .AddRequirements(new JobPilotAccessRequirement(adminOnly: false, allowPasswordChangeOnly: true)));
        });
        services.AddSingleton<IAuthorizationHandler, JobPilotAccessHandler>();
    }

    /// <summary>
    /// API calls get a status code, pages get a redirect. The redirect is built from the dashboard branch's own
    /// path base, because the host's automatic authentication middleware records the path before the branch.
    /// </summary>
    private static Task ApiAwareRedirect(RedirectContext<CookieAuthenticationOptions> ctx, int statusCode)
    {
        var request = ctx.Request;
        if (request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/_blazor"))
        {
            ctx.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        }

        var target = statusCode == StatusCodes.Status401Unauthorized ? "/login" : "/denied";
        var returnUrl = request.Path + request.QueryString;
        var location = request.PathBase + target +
                       (statusCode == StatusCodes.Status401Unauthorized && returnUrl.Length > 1 ? "?returnUrl=" + Uri.EscapeDataString(returnUrl) : string.Empty);
        ctx.Response.Redirect(location);
        return Task.CompletedTask;
    }

    /// <summary>Signs out sessions of users who were removed, disabled or had their access changed.</summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext ctx)
    {
        var resolver = ctx.HttpContext.RequestServices.GetRequiredService<IAccessResolver>();
        if (await resolver.ResolveAsync(ctx.Principal, ctx.HttpContext.RequestAborted) is null)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieScheme);
        }
    }

    /// <summary>Microsoft proved who this is; JobPilot decides whether they may come in (only users an admin added).</summary>
    private static async Task OnEntraTokenValidatedAsync(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal;
        var objectId = principal?.FindFirstValue("oid") ?? principal?.FindFirstValue("http://schemas.microsoft.com/identity/claims/objectidentifier");
        var email = principal?.FindFirstValue("email") ?? principal?.FindFirstValue("preferred_username") ?? principal?.FindFirstValue(ClaimTypes.Email);
        var account = ctx.HttpContext.RequestServices.GetRequiredService<AccountService>();

        var result = objectId is null
            ? new SignInResult(SignInStatus.NoAccess)
            : await account.ExternalSignInAsync(UserSource.EntraId, objectId, email, ctx.HttpContext.RequestAborted);

        if (!result.Succeeded || result.User is null)
        {
            ctx.HandleResponse();
            ctx.Response.Redirect(ctx.Request.PathBase + "/login?error=no-access");
            return;
        }

        ctx.Principal = AccountService.CreatePrincipal(result.User);
        ctx.Properties!.IsPersistent = false;
        ctx.Properties.RedirectUri = ctx.Request.PathBase + "/";
    }
}

internal sealed class JobPilotAccessRequirement : IAuthorizationRequirement
{
    public JobPilotAccessRequirement(bool adminOnly, bool allowPasswordChangeOnly = false)
    {
        AdminOnly = adminOnly;
        AllowPasswordChangeOnly = allowPasswordChangeOnly;
    }

    public bool AdminOnly { get; }

    /// <summary>When false, sessions signed in with a temporary password are refused until it's changed.</summary>
    public bool AllowPasswordChangeOnly { get; }
}

internal sealed class JobPilotAccessHandler : AuthorizationHandler<JobPilotAccessRequirement>
{
    private readonly IAccessResolver _resolver;

    public JobPilotAccessHandler(IAccessResolver resolver)
    {
        _resolver = resolver;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, JobPilotAccessRequirement requirement)
    {
        if (!requirement.AllowPasswordChangeOnly && context.User.HasClaim(JobPilotAuth.MustChangePasswordClaim, "true"))
        {
            return;
        }

        var access = await _resolver.ResolveAsync(context.User);
        if (access is not null && (!requirement.AdminOnly || access.CanManageAccess))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>Authenticates <c>X-JobPilot-ApiKey</c> against hashed keys in storage.</summary>
internal sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IApiKeyStore _keys;

    public ApiKeyAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IApiKeyStore keys)
        : base(options, logger, encoder)
    {
        _keys = keys;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(JobPilotAuth.ApiKeyHeader, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return AuthenticateResult.NoResult();
        }

        var key = await _keys.FindByHashAsync(ApiKeyHasher.Hash(values.ToString()), Context.RequestAborted);
        if (key is null || !key.IsActive(DateTimeOffset.UtcNow))
        {
            return AuthenticateResult.Fail("Invalid or expired API key.");
        }

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(JobPilotClaims.ApiKeyId, key.Id),
            new Claim(ClaimTypes.Name, key.Name)
        }, JobPilotAuth.ApiKeyScheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}

/// <summary>Gives Core the current principal: the Blazor circuit's auth state, or the HTTP request's user.</summary>
internal sealed class JobPilotPrincipalAccessor : IJobPilotPrincipalAccessor
{
    private readonly IServiceProvider _services;
    private readonly IHttpContextAccessor _httpContext;

    public JobPilotPrincipalAccessor(IServiceProvider services, IHttpContextAccessor httpContext)
    {
        _services = services;
        _httpContext = httpContext;
    }

    public async Task<ClaimsPrincipal?> GetPrincipalAsync()
    {
        if (_services.GetService<AuthenticationStateProvider>() is { } provider)
        {
            try
            {
                return (await provider.GetAuthenticationStateAsync()).User;
            }
            catch (InvalidOperationException)
            {
                // Not inside a Blazor render (for example a REST API request); fall back to the request.
            }
        }

        return _httpContext.HttpContext?.User;
    }
}

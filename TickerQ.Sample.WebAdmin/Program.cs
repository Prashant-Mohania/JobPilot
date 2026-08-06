using global::TickerQ.DependencyInjection;
using JobPilot.Abstractions.Models;
using JobPilot.TickerQ.Extensions;
using JobPilot.Web.Components;
using JobPilot.Web.Extensions;
using Microsoft.EntityFrameworkCore;
using TickerQ.EntityFrameworkCore.DbContextFactory;
using TickerQ.EntityFrameworkCore.DependencyInjection;
using TickerQ.Utilities.Base;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddCascadingAuthenticationState();

builder.Services.AddJobPilotDashboard(builder.Configuration);
builder.Services.Configure<JobPilot.Core.Configuration.JobPilotOptions>(options =>
{
    options.AdditionalAssemblies.Add(typeof(Program).Assembly);
});
builder.Services.AddJobPilotTickerQ<TickerQ.Utilities.Entities.TimeTickerEntity, TickerQ.Utilities.Entities.CronTickerEntity>();

builder.Services.AddTickerQ(options =>
{
    options.AddTickerQDiscovery([typeof(Program).Assembly]);
    options.AddOperationalStore(efOptions =>
    {
        efOptions.UseTickerQDbContext<TickerQDbContext>(dbOptions =>
        {
            var jobPilotOptions = builder.Configuration.GetSection("JobPilot").Get<JobPilot.Core.Configuration.JobPilotOptions>() 
                                  ?? new JobPilot.Core.Configuration.JobPilotOptions();
            var provider = jobPilotOptions.DatabaseProvider;
            var connectionString = jobPilotOptions.ConnectionString;

            if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                dbOptions.UseSqlServer(connectionString);
            }
            else if (string.Equals(provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase) || 
                     string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
            {
                dbOptions.UseNpgsql(connectionString);
            }
            else
            {
                dbOptions.UseSqlite(connectionString);
            }
        });
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TickerQDbContext>();
    db.Database.EnsureCreated();
}


var routePath = builder.Configuration["JobPilot:RoutePath"];
if (!string.IsNullOrWhiteSpace(routePath))
{
    app.UsePathBase(routePath);
}

app.UseTickerQ();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger(options =>
    {
        options.RouteTemplate = "openapi/{documentName}.json";
    });
}

app.UseStaticFiles();
app.UseAntiforgery();

app.UseAuthentication();
app.UseAuthorization();

app.MapPost("/api/dummyauth/login", async (HttpContext context) =>
{
    try 
    {
        var body = await context.Request.ReadFromJsonAsync<Dictionary<string, string>>();
        if (body != null && body.TryGetValue("username", out var user) && body.TryGetValue("password", out var pass))
        {
            var userStore = context.RequestServices.GetService<JobPilot.Core.Security.IJobPilotUserStore>();
            if (userStore != null)
            {
                var validatedUser = await userStore.ValidateUserAsync(user, pass);
                if (validatedUser != null && validatedUser.IsPortalAccessEnabled)
                {
                    return Results.Ok(new
                    {
                        username = validatedUser.Username,
                        firstName = validatedUser.DisplayName ?? validatedUser.Username,
                        email = validatedUser.Email ?? string.Empty,
                        accessToken = $"jp_session_{Guid.NewGuid():N}"
                    });
                }
            }
        }
        return Results.Json(new { message = "Invalid credentials" }, statusCode: 401);
    }
    catch
    {
        return Results.Json(new { message = "Bad Request" }, statusCode: 400);
    }
}).AllowAnonymous();

app.MapJobPilot();

app.Run();

public class SampleJobs
{
    [TickerFunction("SampleFunction")]
    public Task SampleFunctionAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [TickerFunction("SampleFunction2")]
    public Task SampleFunction2Async(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [JobGroup("grp_finance", "Finance & Invoicing")]
    [TickerFunction("Payment.Process")]
    public Task PaymentProcessAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [JobGroup("grp_finance", "Finance & Invoicing")]
    [TickerFunction("Invoice.Generate")]
    public Task InvoiceGenerateAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [JobGroup("grp_system", "System Maintenance")]
    [TickerFunction("System.Cleanup")]
    public Task SystemCleanupAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [JobGroup("grp_system", "System Maintenance")]
    [JobGroup("grp_finance", "Finance & Invoicing")]  // belongs to TWO groups
    [TickerFunction("Auditing.Archive")]
    public Task AuditingArchiveAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [JobGroup("grp_traders", "Trading Operations")]
    [TickerFunction("Trade.Execute")]
    public Task TradeExecuteAsync(TickerFunctionContext context, System.Threading.CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

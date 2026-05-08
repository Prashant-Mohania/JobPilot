using global::TickerQ.DependencyInjection;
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
builder.Services.AddJobPilotTickerQ<TickerQ.Utilities.Entities.TimeTickerEntity, TickerQ.Utilities.Entities.CronTickerEntity>();

builder.Services.AddTickerQ(options =>
{
    options.AddTickerQDiscovery([typeof(Program).Assembly]);
    options.AddOperationalStore(efOptions =>
    {
        efOptions.UseTickerQDbContext<TickerQDbContext>(dbOptions =>
        {
            dbOptions.UseSqlite("Data Source=tickerq-webadmin.db");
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
            if (user == "admin" && pass == "admin")
            {
                return Results.Ok(new
                {
                    username = "admin",
                    firstName = "Admin",
                    email = "admin@example.com",
                    accessToken = "dummy_token_123"
                });
            }
        }
        return Results.Json(new { message = "Invalid credentials" }, statusCode: 400);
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
}

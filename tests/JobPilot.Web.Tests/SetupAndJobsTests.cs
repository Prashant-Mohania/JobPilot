using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using JobPilot.Access;

namespace JobPilot.Web.Tests;

/// <summary>End-to-end: first-run setup, then jobs through the API against a real OpenTicker.</summary>
public sealed class SetupAndJobsTests : IAsyncLifetime
{
    private readonly JobPilotFactory _factory = new();
    private HttpClient _admin = default!;

    public async Task InitializeAsync()
    {
        _admin = _factory.Client();
        var setup = await JobPilotFactory.SetupAsync(_admin);
        Assert.Equal(HttpStatusCode.Redirect, setup.StatusCode);
    }

    public Task DisposeAsync()
    {
        _factory.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Dashboard_scripts_are_served()
    {
        // Without this file every signed-in page is blank, and .NET 10 only includes it when the host asks for it.
        var script = await _factory.Client().GetAsync("/jobpilot/_framework/blazor.web.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
    }

    [Fact]
    public async Task Setup_signs_in_the_first_admin_and_then_closes()
    {
        var me = await _admin.GetFromJsonAsync<JsonObject>("/jobpilot/api/v1/me");
        Assert.Equal("Admin", me!["role"]!.GetValue<string>());
        Assert.True(me["canManageAccess"]!.GetValue<bool>());

        var again = await _factory.Client().GetAsync("/jobpilot/setup");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.EndsWith("/login", JobPilotFactory.Location(again));

        // Posting the setup form directly (without the page) creates nothing.
        var direct = await _factory.Client().PostAsync("/jobpilot/setup", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "setup", ["Input.DisplayName"] = "Intruder", ["Input.Username"] = "intruder",
            ["Input.Password"] = JobPilotFactory.Password, ["Input.Confirm"] = JobPilotFactory.Password
        }));
        Assert.NotEqual(HttpStatusCode.OK, direct.StatusCode);
        var intruder = await JobPilotFactory.SignInAsync(_factory.Client(), "intruder");
        Assert.Equal(HttpStatusCode.OK, intruder.StatusCode); // form shown again: no such user
    }

    [Fact]
    public async Task Lists_the_functions_OpenTicker_discovered()
    {
        var functions = await _admin.GetFromJsonAsync<JsonArray>("/jobpilot/api/v1/functions");
        var names = functions!.Select(f => f!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("Heartbeat", names);
        Assert.Contains("Payment.Process", names);
    }

    [Fact]
    public async Task A_job_started_now_runs_to_completion()
    {
        var created = await _admin.PostAsJsonAsync("/jobpilot/api/v1/jobs", new { function = "System.Cleanup", description = "integration" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();

        var status = await WaitForStatusAsync($"/jobpilot/api/v1/jobs/{id}", s => s is "Succeeded" or "Failed");
        Assert.Equal("Succeeded", status);
    }

    [Fact]
    public async Task Invalid_requests_get_clear_400s()
    {
        var badJson = await _admin.PostAsJsonAsync("/jobpilot/api/v1/jobs", new { function = "Heartbeat", argumentsJson = "{nope" });
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        var unknown = await _admin.PostAsJsonAsync("/jobpilot/api/v1/jobs", new { function = "Does.Not.Exist" });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var badCron = await _admin.PostAsJsonAsync("/jobpilot/api/v1/recurring", new { function = "Heartbeat", cron = "*/5 * * * *" });
        Assert.Equal(HttpStatusCode.BadRequest, badCron.StatusCode);
    }

    [Fact]
    public async Task Recurring_jobs_can_be_paused_resumed_and_run_now()
    {
        var created = await _admin.PostAsJsonAsync("/jobpilot/api/v1/recurring", new { function = "Heartbeat", cron = "0 0 3 * * *", description = "nightly" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PostAsync($"/jobpilot/api/v1/recurring/{id}/pause", null)).StatusCode);
        var paused = await _admin.GetFromJsonAsync<JsonObject>($"/jobpilot/api/v1/recurring/{id}");
        Assert.False(paused!["summary"]!["isEnabled"]!.GetValue<bool>());
        Assert.Null(paused["summary"]!["nextRunAt"]);

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PostAsync($"/jobpilot/api/v1/recurring/{id}/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await _admin.PostAsync($"/jobpilot/api/v1/recurring/{id}/trigger", null)).StatusCode);

        var status = await WaitForStatusAsync($"/jobpilot/api/v1/recurring/{id}/runs", s => s is "Succeeded" or "Failed", runs: true);
        Assert.Equal("Succeeded", status);
    }

    [Fact]
    public async Task Chains_run_their_steps_in_order()
    {
        var created = await _admin.PostAsJsonAsync("/jobpilot/api/v1/chains", new
        {
            name = "Integration chain",
            rootFunction = "System.Cleanup",
            steps = new object[] { new { function = "Heartbeat", condition = "OnSuccess" }, new { function = "System.Cleanup", condition = "Always" } }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();

        var status = await WaitForStatusAsync($"/jobpilot/api/v1/chains/{id}", s => s is "Succeeded" or "Failed", chain: true);
        Assert.Equal("Succeeded", status);

        var tooLong = await _admin.PostAsJsonAsync("/jobpilot/api/v1/chains", new
        {
            name = "Too long", rootFunction = "Heartbeat",
            steps = Enumerable.Range(0, 3).Select(_ => new { function = "Heartbeat" }).ToArray()
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Group_scoped_users_only_see_their_groups()
    {
        await _factory.AddUserAsync("finance-1", BuiltInRoles.ViewerId, groups: new[] { "grp_finance" });
        var client = _factory.Client();
        await JobPilotFactory.SignInAsync(client, "finance-1");

        var functions = await client.GetFromJsonAsync<JsonArray>("/jobpilot/api/v1/functions");
        var names = functions!.Select(f => f!["name"]!.GetValue<string>()).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Auditing.Archive", "Invoice.Generate", "Payment.Process" }, names);
    }

    private async Task<string?> WaitForStatusAsync(string url, Func<string?, bool> done, bool runs = false, bool chain = false)
    {
        string? status = null;
        for (var i = 0; i < 60; i++)
        {
            var json = await _admin.GetFromJsonAsync<JsonObject>(url, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (runs)
            {
                // The newest run may be the next scheduled one, which OpenTicker queues ahead of time.
                var statuses = json!["items"]!.AsArray().Select(r => r!["status"]!.GetValue<string>()).ToList();
                status = statuses.FirstOrDefault(done) ?? statuses.FirstOrDefault();
            }
            else
            {
                status = json!["summary"]!["status"]!.GetValue<string>();
            }

            if (done(status))
            {
                return status;
            }

            await Task.Delay(500);
        }

        return status;
    }
}

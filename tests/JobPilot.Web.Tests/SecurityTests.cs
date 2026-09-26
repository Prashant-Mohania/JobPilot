using System.Net;
using System.Net.Http.Json;
using JobPilot.Access;
using JobPilot.Web.Auth;

namespace JobPilot.Web.Tests;

public sealed class SecurityTests : IClassFixture<JobPilotFactory>
{
    private readonly JobPilotFactory _factory;

    public SecurityTests(JobPilotFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("GET", "/jobpilot/api/v1/jobs")]
    [InlineData("GET", "/jobpilot/api/v1/recurring")]
    [InlineData("GET", "/jobpilot/api/v1/host")]
    [InlineData("POST", "/jobpilot/api/v1/host/Stop")]
    [InlineData("POST", "/jobpilot/api/v1/jobs")]
    [InlineData("DELETE", "/jobpilot/api/v1/jobs/00000000-0000-0000-0000-000000000000")]
    public async Task Api_refuses_anonymous_callers(string method, string path)
    {
        var response = await _factory.Client().SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Api_refuses_unknown_api_keys()
    {
        var client = _factory.Client();
        client.DefaultRequestHeaders.Add(JobPilotAuth.ApiKeyHeader, ApiKeyHasher.Generate());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/jobpilot/api/v1/jobs")).StatusCode);
    }

    [Fact]
    public async Task Dashboard_pages_redirect_anonymous_visitors_to_sign_in()
    {
        var response = await _factory.Client().GetAsync("/jobpilot/jobs");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/jobpilot/login", JobPilotFactory.Location(response));
    }

    [Fact]
    public async Task Unknown_people_cannot_sign_in()
    {
        var client = _factory.Client();
        var response = await JobPilotFactory.SignInAsync(client, "stranger-" + Guid.NewGuid().ToString("N")[..6]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // form shown again
        Assert.Contains("Wrong username or password", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/jobpilot/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Viewer_can_read_but_not_change_anything()
    {
        await _factory.AddUserAsync("viewer-1", BuiltInRoles.ViewerId);
        var client = _factory.Client();
        Assert.Equal(HttpStatusCode.Redirect, (await JobPilotFactory.SignInAsync(client, "viewer-1")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/jobpilot/api/v1/jobs")).StatusCode);
        var create = await client.PostAsJsonAsync("/jobpilot/api/v1/jobs", new { function = "Heartbeat" });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/jobpilot/api/v1/host/Stop", null)).StatusCode);
    }

    [Fact]
    public async Task Viewer_cannot_open_admin_pages()
    {
        await _factory.AddUserAsync("viewer-2", BuiltInRoles.ViewerId);
        var client = _factory.Client();
        await JobPilotFactory.SignInAsync(client, "viewer-2");

        var response = await client.GetAsync("/jobpilot/access/users");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/jobpilot/denied", JobPilotFactory.Location(response));
    }

    [Fact]
    public async Task Temporary_password_sessions_can_only_change_the_password()
    {
        await _factory.AddUserAsync("invited-1", BuiltInRoles.OperatorId, mustChangePassword: true);
        var client = _factory.Client();
        var signIn = await JobPilotFactory.SignInAsync(client, "invited-1");

        Assert.Equal("/jobpilot/account/password", JobPilotFactory.Location(signIn));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/jobpilot/api/v1/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/jobpilot/account/password")).StatusCode);
    }

    [Fact]
    public async Task Operator_api_key_can_run_but_not_create_or_delete()
    {
        var key = await _factory.AddApiKeyAsync(BuiltInRoles.OperatorId);
        var client = _factory.Client();
        client.DefaultRequestHeaders.Add(JobPilotAuth.ApiKeyHeader, key);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/jobpilot/api/v1/recurring")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/jobpilot/api/v1/jobs", new { function = "Heartbeat" })).StatusCode);
    }
}

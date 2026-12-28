using System.Net;
using System.Text.RegularExpressions;
using JobPilot.Access;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.Web.Tests;

/// <summary>A sample host (OpenTicker on .NET 10, Quartz.NET below) with its data in throwaway SQLite files.</summary>
public sealed partial class JobPilotFactory : WebApplicationFactory<Program>
{
    public const string Password = "correct-horse-battery";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "jobpilot-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_directory);
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:JobPilot", $"Data Source={Path.Combine(_directory, "jobpilot.db")}");
        builder.UseSetting("ConnectionStrings:OpenTicker", $"Data Source={Path.Combine(_directory, "openticker.db")}");
        builder.UseSetting("Sample:SeedDemoData", "false");
        builder.UseSetting("JobPilot:LiveUpdates:Enabled", "false");
    }

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    public async Task<JobPilotUser> AddUserAsync(string username, string roleId, bool mustChangePassword = false, IEnumerable<string>? groups = null)
    {
        using var scope = Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<JobPilotUser>>();
        var user = new JobPilotUser
        {
            Username = username,
            NormalizedUsername = JobPilotUser.Normalize(username),
            DisplayName = username,
            RoleId = roleId,
            MustChangePassword = mustChangePassword,
            AllGroups = groups is null,
            GroupIds = groups?.ToList() ?? new List<string>()
        };
        user.PasswordHash = hasher.HashPassword(user, Password);
        await scope.ServiceProvider.GetRequiredService<IUserStore>().AddAsync(user);
        return user;
    }

    public async Task<string> AddApiKeyAsync(string roleId)
    {
        using var scope = Services.CreateScope();
        var secret = ApiKeyHasher.Generate();
        await scope.ServiceProvider.GetRequiredService<IApiKeyStore>().AddAsync(new ApiKey
        {
            Name = "test key", RoleId = roleId, Hash = ApiKeyHasher.Hash(secret), Prefix = ApiKeyHasher.PrefixOf(secret)
        });
        return secret;
    }

    /// <summary>Posts a server-rendered form the way a browser would, including its antiforgery token.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string handler, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path);
        var token = TokenPattern().Match(page).Groups[1].Value;
        var form = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token), ["_handler"] = handler };
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, string username, string password = Password) =>
        PostFormAsync(client, "/jobpilot/login", "login", new() { ["Input.Username"] = username, ["Input.Password"] = password });

    public static Task<HttpResponseMessage> SetupAsync(HttpClient client, string username = "admin") =>
        PostFormAsync(client, "/jobpilot/setup", "setup", new()
        {
            ["Input.DisplayName"] = "Admin", ["Input.Username"] = username, ["Input.Password"] = Password, ["Input.Confirm"] = Password
        });

    /// <summary>The redirect target as a path, whether the server sent a relative or absolute Location.</summary>
    public static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still hold the file briefly; the temp folder is cleaned up by the OS.
        }
    }
}

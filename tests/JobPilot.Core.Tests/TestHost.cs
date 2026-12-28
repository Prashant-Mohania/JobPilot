using System.Security.Claims;
using JobPilot.Access;
using JobPilot.Options;
using JobPilot.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace JobPilot.Core.Tests;

/// <summary>JobPilot core services over an in-memory SQLite database, with a switchable current principal.</summary>
public sealed class TestHost : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    private TestHost(ServiceProvider services, SqliteConnection connection, TestPrincipal principal)
    {
        Services = services;
        _connection = connection;
        Principal = principal;
    }

    public ServiceProvider Services { get; }

    public TestPrincipal Principal { get; }

    public static async Task<TestHost> StartAsync(Action<JobPilotOptions>? configure = null)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJobPilotCore()
            .UseEntityFrameworkStorage(o => o.UseSqlite(connection, s => s.MigrationsAssembly(typeof(SqliteStorageExtensions).Assembly.GetName().Name)));
        services.Configure<JobPilotOptions>(o => configure?.Invoke(o));
        var principal = new TestPrincipal();
        services.AddSingleton<IJobPilotPrincipalAccessor>(principal);

        var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>().Where(h => h.GetType().Name == "JobPilotStartup"))
        {
            await hosted.StartAsync(CancellationToken.None);
        }

        return new TestHost(provider, connection, principal);
    }

    public T Get<T>() where T : notnull => Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    /// <summary>Adds a user straight into storage (bypassing admin checks) and returns it.</summary>
    public async Task<JobPilotUser> AddUserAsync(string username, string roleId = BuiltInRoles.ViewerId, string? password = "correct-horse-battery",
        UserSource source = UserSource.Local, string? email = null, bool enabled = true, IEnumerable<string>? groups = null)
    {
        var hasher = Services.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<JobPilotUser>>();
        var user = new JobPilotUser
        {
            Username = username,
            NormalizedUsername = JobPilotUser.Normalize(username),
            DisplayName = username,
            Email = email,
            NormalizedEmail = email is null ? null : JobPilotUser.Normalize(email),
            Source = source,
            RoleId = roleId,
            IsEnabled = enabled,
            AllGroups = groups is null,
            GroupIds = groups?.ToList() ?? new List<string>()
        };
        if (password is not null && source == UserSource.Local)
        {
            user.PasswordHash = hasher.HashPassword(user, password);
        }

        await Get<IUserStore>().AddAsync(user);
        return user;
    }

    public void SignInAs(JobPilotUser? user) => Principal.Current = user is null ? null : AccountService.CreatePrincipal(user);

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await _connection.DisposeAsync();
    }

    public sealed class TestPrincipal : IJobPilotPrincipalAccessor
    {
        public ClaimsPrincipal? Current { get; set; }

        public Task<ClaimsPrincipal?> GetPrincipalAsync() => Task.FromResult(Current);
    }
}

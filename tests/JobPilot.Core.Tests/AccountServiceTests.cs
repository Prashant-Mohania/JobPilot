using JobPilot.Access;
using JobPilot.Options;

namespace JobPilot.Core.Tests;

public sealed class AccountServiceTests
{
    [Fact]
    public async Task Setup_creates_the_first_admin_once()
    {
        await using var host = await TestHost.StartAsync();
        var accounts = host.Get<AccountService>();

        Assert.True(await accounts.IsSetupRequiredAsync());
        var admin = await accounts.CreateFirstAdminAsync("Ada", "ada", null, "correct-horse-battery", null);

        Assert.Equal(BuiltInRoles.AdminId, admin.RoleId);
        Assert.False(await accounts.IsSetupRequiredAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => accounts.CreateFirstAdminAsync("Eve", "eve", null, "correct-horse-battery", null));
    }

    [Fact]
    public async Task Setup_rejects_short_passwords()
    {
        await using var host = await TestHost.StartAsync();
        await Assert.ThrowsAsync<JobPilotValidationException>(() => host.Get<AccountService>().CreateFirstAdminAsync("Ada", "ada", null, "short", null));
    }

    [Fact]
    public async Task Setup_token_is_required_when_configured()
    {
        await using var host = await TestHost.StartAsync(o => o.Authentication.RequireSetupToken = true);
        var accounts = host.Get<AccountService>();
        await Assert.ThrowsAsync<JobPilotValidationException>(() => accounts.CreateFirstAdminAsync("Ada", "ada", null, "correct-horse-battery", "wrong"));

        var token = host.Get<SetupTokenProvider>().Token;
        var admin = await accounts.CreateFirstAdminAsync("Ada", "ada", null, "correct-horse-battery", token);
        Assert.NotNull(admin);
    }

    [Fact]
    public async Task Unknown_username_cannot_sign_in()
    {
        await using var host = await TestHost.StartAsync();
        var result = await host.Get<AccountService>().PasswordSignInAsync("nobody", "correct-horse-battery");
        Assert.Equal(SignInStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public async Task Blank_password_never_signs_in()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("admin", BuiltInRoles.AdminId);
        var result = await host.Get<AccountService>().PasswordSignInAsync("admin", "");
        Assert.Equal(SignInStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public async Task Correct_password_signs_in_case_insensitively()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("Ada");
        var result = await host.Get<AccountService>().PasswordSignInAsync("ADA", "correct-horse-battery");
        Assert.Equal(SignInStatus.Success, result.Status);
    }

    [Fact]
    public async Task Disabled_user_is_refused_even_with_the_right_password()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("ada", enabled: false);
        var result = await host.Get<AccountService>().PasswordSignInAsync("ada", "correct-horse-battery");
        Assert.Equal(SignInStatus.NoAccess, result.Status);
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account()
    {
        await using var host = await TestHost.StartAsync(o => o.Authentication.Lockout = new LockoutOptions { MaxFailedAttempts = 3, Duration = TimeSpan.FromMinutes(5) });
        await host.AddUserAsync("ada");
        var accounts = host.Get<AccountService>();

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(SignInStatus.InvalidCredentials, (await accounts.PasswordSignInAsync("ada", "wrong-password-123")).Status);
        }

        Assert.Equal(SignInStatus.LockedOut, (await accounts.PasswordSignInAsync("ada", "wrong-password-123")).Status);
        Assert.Equal(SignInStatus.LockedOut, (await accounts.PasswordSignInAsync("ada", "correct-horse-battery")).Status);
    }

    [Fact]
    public async Task External_sign_in_never_creates_users()
    {
        await using var host = await TestHost.StartAsync();
        var result = await host.Get<AccountService>().ExternalSignInAsync(UserSource.EntraId, "object-id-1", "someone@company.com");

        Assert.Equal(SignInStatus.NoAccess, result.Status);
        Assert.Empty(await host.Get<IUserStore>().ListAsync());
    }

    [Fact]
    public async Task External_sign_in_binds_a_pre_added_user_by_email_then_by_id()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("ada", password: null, source: UserSource.EntraId, email: "Ada@Company.com");
        var accounts = host.Get<AccountService>();

        var first = await accounts.ExternalSignInAsync(UserSource.EntraId, "object-id-1", "ada@company.com");
        Assert.Equal(SignInStatus.Success, first.Status);

        // Once bound, a different identity with the same email is refused.
        var impostor = await accounts.ExternalSignInAsync(UserSource.EntraId, "object-id-2", "ada@company.com");
        Assert.Equal(SignInStatus.NoAccess, impostor.Status);

        var again = await accounts.ExternalSignInAsync(UserSource.EntraId, "object-id-1", null);
        Assert.Equal(SignInStatus.Success, again.Status);
    }

    [Fact]
    public async Task Entra_users_cannot_use_the_password_form()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("ada", password: null, source: UserSource.EntraId, email: "ada@company.com");
        var result = await host.Get<AccountService>().PasswordSignInAsync("ada", "anything-at-all-123");
        Assert.Equal(SignInStatus.UseExternalProvider, result.Status);
    }

    [Fact]
    public async Task Ldap_users_are_refused_when_ldap_is_not_enabled()
    {
        await using var host = await TestHost.StartAsync();
        await host.AddUserAsync("ada", password: null, source: UserSource.Ldap);
        var result = await host.Get<AccountService>().PasswordSignInAsync("ada", "anything-at-all-123");
        Assert.Equal(SignInStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public async Task Changing_password_rotates_the_security_stamp()
    {
        await using var host = await TestHost.StartAsync();
        var user = await host.AddUserAsync("ada");
        await host.Get<AccountService>().ChangePasswordAsync(user.Id, "correct-horse-battery", "another-long-password");

        var stored = await host.Get<IUserStore>().FindByIdAsync(user.Id);
        Assert.NotEqual(user.SecurityStamp, stored!.SecurityStamp);
        Assert.Equal(SignInStatus.Success, (await host.Get<AccountService>().PasswordSignInAsync("ada", "another-long-password")).Status);
    }
}

using JobPilot.Access;

namespace JobPilot.Core.Tests;

public sealed class AccessTests
{
    [Fact]
    public async Task Only_admins_can_manage_access()
    {
        await using var host = await TestHost.StartAsync();
        var viewer = await host.AddUserAsync("viewer");
        host.SignInAs(viewer);

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Get<AccessAdminService>().ListUsersAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => host.Get<AccessAdminService>().CreateUserAsync(
            new UserInput("eve", "Eve", null, UserSource.Local, null, BuiltInRoles.AdminId, true, Array.Empty<string>(), true)));
    }

    [Fact]
    public async Task Admin_adds_a_local_user_with_a_temporary_password_that_must_be_changed()
    {
        await using var host = await TestHost.StartAsync();
        host.SignInAs(await host.AddUserAsync("admin", BuiltInRoles.AdminId));

        var created = await host.Get<AccessAdminService>().CreateUserAsync(
            new UserInput("neha", "Neha", "neha@company.com", UserSource.Local, null, BuiltInRoles.OperatorId, true, Array.Empty<string>(), true));

        Assert.NotNull(created.TemporaryPassword);
        Assert.True(created.TemporaryPassword!.Length >= AccountService.MinimumPasswordLength);
        var result = await host.Get<AccountService>().PasswordSignInAsync("neha", created.TemporaryPassword);
        Assert.Equal(SignInStatus.PasswordChangeRequired, result.Status);
    }

    [Fact]
    public async Task The_last_admin_cannot_be_demoted_disabled_or_removed()
    {
        await using var host = await TestHost.StartAsync();
        var admin = await host.AddUserAsync("admin", BuiltInRoles.AdminId);
        host.SignInAs(admin);
        var service = host.Get<AccessAdminService>();

        await Assert.ThrowsAsync<JobPilotValidationException>(() => service.UpdateUserAsync(admin.Id,
            new UserInput("admin", "admin", null, UserSource.Local, null, BuiltInRoles.ViewerId, true, Array.Empty<string>(), true)));
        await Assert.ThrowsAsync<JobPilotValidationException>(() => service.UpdateUserAsync(admin.Id,
            new UserInput("admin", "admin", null, UserSource.Local, null, BuiltInRoles.AdminId, true, Array.Empty<string>(), false)));
        await Assert.ThrowsAsync<JobPilotValidationException>(() => service.DeleteUserAsync(admin.Id));
    }

    [Fact]
    public async Task Changing_a_user_revokes_their_existing_session_access()
    {
        await using var host = await TestHost.StartAsync();
        var admin = await host.AddUserAsync("admin", BuiltInRoles.AdminId);
        var ada = await host.AddUserAsync("ada", BuiltInRoles.OperatorId);
        var adaSession = AccountService.CreatePrincipal(ada);
        var resolver = host.Get<IAccessResolver>();
        Assert.NotNull(await resolver.ResolveAsync(adaSession));

        host.SignInAs(admin);
        await host.Get<AccessAdminService>().UpdateUserAsync(ada.Id,
            new UserInput("ada", "ada", null, UserSource.Local, null, BuiltInRoles.ViewerId, true, Array.Empty<string>(), true));

        Assert.Null(await resolver.ResolveAsync(adaSession)); // old stamp: signed out on next request
    }

    [Fact]
    public async Task Api_keys_are_hashed_and_cannot_have_admin_roles()
    {
        await using var host = await TestHost.StartAsync();
        host.SignInAs(await host.AddUserAsync("admin", BuiltInRoles.AdminId));
        var service = host.Get<AccessAdminService>();

        await Assert.ThrowsAsync<JobPilotValidationException>(() =>
            service.CreateApiKeyAsync(new ApiKeyInput("ci", BuiltInRoles.AdminId, true, Array.Empty<string>(), null)));

        var created = await service.CreateApiKeyAsync(new ApiKeyInput("ci", BuiltInRoles.OperatorId, true, Array.Empty<string>(), null));
        var stored = await host.Get<IApiKeyStore>().FindByIdAsync(created.Key.Id);
        Assert.NotEqual(created.Secret, stored!.Hash);
        Assert.Equal(ApiKeyHasher.Hash(created.Secret), stored.Hash);
        Assert.StartsWith(stored.Prefix, created.Secret);
    }

    [Fact]
    public async Task Built_in_roles_are_seeded_and_read_only()
    {
        await using var host = await TestHost.StartAsync();
        host.SignInAs(await host.AddUserAsync("admin", BuiltInRoles.AdminId));
        var roles = await host.Get<AccessAdminService>().ListRolesAsync();

        Assert.Equal(new[] { "Admin", "Manager", "Operator", "Viewer" }, roles.Select(r => r.Name));
        await Assert.ThrowsAsync<JobPilotValidationException>(() => host.Get<AccessAdminService>().DeleteRoleAsync(BuiltInRoles.ViewerId));
    }

    [Theory]
    [InlineData("Payment.Process", "Payment.*", true)]
    [InlineData("Payment.Process", "payment.process", true)]
    [InlineData("Invoice.Generate", "Payment.*", false)]
    [InlineData("A1", "A?", true)]
    [InlineData("A12", "A?", false)]
    [InlineData("Anything", "*", true)]
    public void Patterns_match_function_names(string function, string pattern, bool expected) =>
        Assert.Equal(expected, JobPilotAuthorizer.Matches(function, pattern));

    [Fact]
    public void First_matching_rule_decides_and_no_match_means_no_access()
    {
        var role = new JobPilotRole
        {
            Rules =
            {
                new RoleRule { Pattern = "Payment.*", Permissions = Permission.View | Permission.Run },
                new RoleRule { Pattern = "*", Permissions = Permission.View }
            }
        };
        var access = new JobPilotAccess(AccessKind.User, "u", "U", role, true, new HashSet<string>());

        Assert.Equal(Permission.View | Permission.Run, JobPilotAuthorizer.Evaluate(access, "Payment.Process", Array.Empty<string>()));
        Assert.Equal(Permission.View, JobPilotAuthorizer.Evaluate(access, "System.Cleanup", Array.Empty<string>()));

        var narrow = access with { Role = new JobPilotRole { Rules = { new RoleRule { Pattern = "Payment.*", Permissions = Permission.All } } } };
        Assert.Equal(Permission.None, JobPilotAuthorizer.Evaluate(narrow, "System.Cleanup", Array.Empty<string>()));
    }

    [Fact]
    public void Group_scope_hides_functions_outside_the_users_groups()
    {
        var role = BuiltInRoles.Create().Single(r => r.Id == BuiltInRoles.OperatorId);
        var scoped = new JobPilotAccess(AccessKind.User, "u", "U", role, false, new HashSet<string> { "grp_finance" });

        Assert.NotEqual(Permission.None, JobPilotAuthorizer.Evaluate(scoped, "Payment.Process", new[] { "grp_finance" }));
        Assert.Equal(Permission.None, JobPilotAuthorizer.Evaluate(scoped, "System.Cleanup", new[] { "grp_system" }));
        Assert.Equal(Permission.None, JobPilotAuthorizer.Evaluate(scoped, "Ungrouped", Array.Empty<string>()));
    }

    [Fact]
    public void Generated_api_keys_are_long_and_unique()
    {
        var a = ApiKeyHasher.Generate();
        var b = ApiKeyHasher.Generate();
        Assert.NotEqual(a, b);
        Assert.StartsWith("jp_", a);
        Assert.True(a.Length > 40);
    }
}

using System.Security.Claims;
using JobPilot.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Access;

public enum SignInStatus
{
    Success,

    /// <summary>Signed in, but a new password must be chosen first.</summary>
    PasswordChangeRequired,

    /// <summary>Wrong username or password. Also returned for unknown usernames so they can't be discovered.</summary>
    InvalidCredentials,

    LockedOut,

    /// <summary>The person proved who they are, but no admin has given them access (unknown or disabled).</summary>
    NoAccess,

    /// <summary>This account signs in with Microsoft, not a password.</summary>
    UseExternalProvider
}

public sealed record SignInResult(SignInStatus Status, JobPilotUser? User = null, DateTimeOffset? LockedUntil = null)
{
    public bool Succeeded => Status is SignInStatus.Success or SignInStatus.PasswordChangeRequired;
}

/// <summary>
/// Sign-in rules: only users an admin has added (and not disabled) can sign in. Every sign-in method,
/// including Entra ID, LDAP and the remote endpoint, is checked against the JobPilot user list first.
/// </summary>
public sealed class AccountService
{
    public const int MinimumPasswordLength = 12;

    private readonly IUserStore _users;
    private readonly IEnumerable<IExternalPasswordValidator> _validators;
    private readonly IPasswordHasher<JobPilotUser> _hasher;
    private readonly IAccessResolver _resolver;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly SetupTokenProvider _setupToken;
    private readonly ILogger<AccountService> _logger;

    public AccountService(IUserStore users, IEnumerable<IExternalPasswordValidator> validators,
        IPasswordHasher<JobPilotUser> hasher, IAccessResolver resolver, IOptionsMonitor<JobPilotOptions> options,
        SetupTokenProvider setupToken, ILogger<AccountService> logger)
    {
        _users = users;
        _validators = validators;
        _hasher = hasher;
        _resolver = resolver;
        _options = options;
        _setupToken = setupToken;
        _logger = logger;
    }

    public async Task<bool> IsSetupRequiredAsync(CancellationToken cancellationToken = default) =>
        !await _users.AnyAsync(cancellationToken);

    public bool SetupRequiresToken => _options.CurrentValue.Authentication.RequireSetupToken;

    /// <summary>Creates the first admin. Only works while there are no users at all.</summary>
    public async Task<JobPilotUser> CreateFirstAdminAsync(string displayName, string username, string? email, string password,
        string? setupToken, CancellationToken cancellationToken = default)
    {
        if (await _users.AnyAsync(cancellationToken))
        {
            throw new ForbiddenException("Setup is already complete.");
        }

        if (SetupRequiresToken && !_setupToken.Verify(setupToken))
        {
            throw new JobPilotValidationException("The setup token is not correct. Find it in the server log.");
        }

        ValidateUsername(username);
        ValidatePassword(password);

        var user = new JobPilotUser
        {
            Username = username.Trim(),
            NormalizedUsername = JobPilotUser.Normalize(username),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName.Trim(),
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            NormalizedEmail = string.IsNullOrWhiteSpace(email) ? null : JobPilotUser.Normalize(email),
            Source = UserSource.Local,
            RoleId = BuiltInRoles.AdminId,
            AllGroups = true
        };
        user.PasswordHash = _hasher.HashPassword(user, password);
        await _users.AddAsync(user, cancellationToken);
        _logger.LogInformation("First admin {Username} created through setup.", user.Username);
        return user;
    }

    /// <summary>Username + password sign-in for local, LDAP and remote-endpoint users.</summary>
    public async Task<SignInResult> PasswordSignInAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return new SignInResult(SignInStatus.InvalidCredentials);
        }

        var user = await _users.FindByUsernameAsync(JobPilotUser.Normalize(username), cancellationToken);
        if (user is null)
        {
            // Same work as a real check, so response time doesn't reveal whether the username exists.
            _hasher.VerifyHashedPassword(new JobPilotUser(), DummyHash.Value, password);
            _logger.LogInformation("Sign-in refused for unknown username {Username}.", username);
            return new SignInResult(SignInStatus.InvalidCredentials);
        }

        var now = DateTimeOffset.UtcNow;
        if (user.LockedUntil is { } lockedUntil && lockedUntil > now)
        {
            return new SignInResult(SignInStatus.LockedOut, LockedUntil: lockedUntil);
        }

        if (user.Source == UserSource.EntraId)
        {
            return new SignInResult(SignInStatus.UseExternalProvider);
        }

        var valid = await VerifyPasswordAsync(user, password, cancellationToken);
        if (!valid)
        {
            await RecordFailureAsync(user, now, cancellationToken);
            return user.LockedUntil > now
                ? new SignInResult(SignInStatus.LockedOut, LockedUntil: user.LockedUntil)
                : new SignInResult(SignInStatus.InvalidCredentials);
        }

        if (!user.IsEnabled)
        {
            _logger.LogInformation("Sign-in refused for disabled user {Username}.", user.Username);
            return new SignInResult(SignInStatus.NoAccess);
        }

        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.LastSeenAt = now;
        await _users.UpdateAsync(user, cancellationToken);

        return new SignInResult(user.MustChangePassword && user.Source == UserSource.Local
            ? SignInStatus.PasswordChangeRequired
            : SignInStatus.Success, user);
    }

    /// <summary>
    /// Sign-in after an external identity provider (Entra ID) has authenticated the person.
    /// Matches an existing JobPilot user by external id, then by email; never creates one.
    /// </summary>
    public async Task<SignInResult> ExternalSignInAsync(UserSource source, string externalId, string? email, CancellationToken cancellationToken = default)
    {
        var user = await _users.FindByExternalIdAsync(source, externalId, cancellationToken);
        if (user is null && !string.IsNullOrWhiteSpace(email))
        {
            user = await _users.FindByEmailAsync(source, JobPilotUser.Normalize(email), cancellationToken);
            if (user is not null && string.IsNullOrEmpty(user.ExternalId))
            {
                user.ExternalId = externalId; // bind the pre-assigned user to this identity
            }
            else if (user is not null && user.ExternalId != externalId)
            {
                user = null; // email matches a user already bound to another identity
            }
        }

        if (user is null || !user.IsEnabled)
        {
            _logger.LogInformation("{Source} sign-in refused for {Email} ({ExternalId}): no access granted.", source, email, externalId);
            return new SignInResult(SignInStatus.NoAccess);
        }

        user.LastSeenAt = DateTimeOffset.UtcNow;
        await _users.UpdateAsync(user, cancellationToken);
        return new SignInResult(SignInStatus.Success, user);
    }

    public async Task ChangePasswordAsync(string userId, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await _users.FindByIdAsync(userId, cancellationToken) ?? throw new NotFoundException("User not found.");
        if (user.Source != UserSource.Local)
        {
            throw new JobPilotValidationException("This account's password is managed outside JobPilot.");
        }

        if (!await VerifyPasswordAsync(user, currentPassword, cancellationToken))
        {
            throw new JobPilotValidationException("The current password is not correct.");
        }

        ValidatePassword(newPassword);
        if (newPassword == currentPassword)
        {
            throw new JobPilotValidationException("Choose a password you haven't used here before.");
        }

        user.PasswordHash = _hasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        user.SecurityStamp = JobPilotUser.NewStamp();
        await _users.UpdateAsync(user, cancellationToken);
        _resolver.Invalidate(user.Id);
    }

    /// <summary>Claims stored in the sign-in cookie: identity only. Permissions are resolved on every request.</summary>
    public static ClaimsPrincipal CreatePrincipal(JobPilotUser user)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(JobPilotClaims.UserId, user.Id),
            new Claim(JobPilotClaims.SecurityStamp, user.SecurityStamp),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.NameIdentifier, user.Username)
        }, JobPilotClaims.AuthenticationType, ClaimTypes.Name, ClaimTypes.Role);
        return new ClaimsPrincipal(identity);
    }

    public static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
        {
            throw new JobPilotValidationException($"Passwords need at least {MinimumPasswordLength} characters.");
        }
    }

    public static void ValidateUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 2 || username.Length > 100)
        {
            throw new JobPilotValidationException("Usernames need 2 to 100 characters.");
        }
    }

    private async Task<bool> VerifyPasswordAsync(JobPilotUser user, string password, CancellationToken cancellationToken)
    {
        if (user.Source == UserSource.Local)
        {
            if (string.IsNullOrEmpty(user.PasswordHash))
            {
                return false;
            }

            var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
            if (result == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = _hasher.HashPassword(user, password);
            }

            return result != PasswordVerificationResult.Failed;
        }

        var validator = _validators.FirstOrDefault(v => v.Source == user.Source && v.IsEnabled);
        if (validator is null)
        {
            _logger.LogWarning("User {Username} signs in with {Source}, but that sign-in method is not enabled.", user.Username, user.Source);
            return false;
        }

        return await validator.ValidateAsync(user.ExternalId ?? user.Username, password, cancellationToken);
    }

    private async Task RecordFailureAsync(JobPilotUser user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lockout = _options.CurrentValue.Authentication.Lockout;
        user.FailedSignIns++;
        if (lockout.MaxFailedAttempts > 0 && user.FailedSignIns >= lockout.MaxFailedAttempts)
        {
            user.LockedUntil = now + lockout.Duration;
            user.FailedSignIns = 0;
            _logger.LogWarning("User {Username} locked out until {LockedUntil} after repeated failed sign-ins.", user.Username, user.LockedUntil);
        }

        await _users.UpdateAsync(user, cancellationToken);
    }

    private static class DummyHash
    {
        public static readonly string Value = new PasswordHasher<JobPilotUser>().HashPassword(new JobPilotUser(), Guid.NewGuid().ToString());
    }
}

/// <summary>Holds the one-time setup token and logs it, when <c>RequireSetupToken</c> is on.</summary>
public sealed class SetupTokenProvider
{
    private readonly Lazy<string> _token = new(() => ApiKeyHasher.Generate()[3..19]);

    public string Token => _token.Value;

    public bool Verify(string? candidate) =>
        candidate is not null &&
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(candidate.Trim()), System.Text.Encoding.UTF8.GetBytes(Token));
}

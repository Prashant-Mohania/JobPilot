using System.DirectoryServices.Protocols;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using JobPilot.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPilot.Access;

/// <summary>Checks a password against an external system. Never creates users; the user must already exist in JobPilot.</summary>
public interface IExternalPasswordValidator
{
    UserSource Source { get; }
    bool IsEnabled { get; }
    Task<bool> ValidateAsync(string login, string password, CancellationToken cancellationToken = default);
}

internal sealed class RemoteEndpointPasswordValidator : IExternalPasswordValidator
{
    public const string HttpClientName = "JobPilot.RemoteEndpoint";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly ILogger<RemoteEndpointPasswordValidator> _logger;

    public RemoteEndpointPasswordValidator(IHttpClientFactory httpClientFactory, IOptionsMonitor<JobPilotOptions> options,
        ILogger<RemoteEndpointPasswordValidator> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public UserSource Source => UserSource.RemoteEndpoint;

    public bool IsEnabled => _options.CurrentValue.Authentication.RemoteEndpoint is { Enabled: true, LoginUrl.Length: > 0 };

    public async Task<bool> ValidateAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        var options = _options.CurrentValue.Authentication.RemoteEndpoint;
        if (!IsEnabled || string.IsNullOrEmpty(password))
        {
            return false;
        }

        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(options.HttpMethod), options.LoginUrl);
            foreach (var header in options.Headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, ReplaceTokens(header.Value, login, password));
            }

            var payload = new JsonObject { [options.UsernameField] = login, [options.PasswordField] = password };
            foreach (var pair in options.Body)
            {
                payload[pair.Key] = ReplaceTokens(pair.Value, login, password);
            }

            request.Content = JsonContent.Create(payload);

            var client = _httpClientFactory.CreateClient(HttpClientName);
            client.Timeout = options.Timeout;
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(options.SuccessJsonPath))
            {
                return true;
            }

            JsonNode? json = null;
            try
            {
                json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
            }
            catch (System.Text.Json.JsonException)
            {
                return false;
            }

            return IsTruthy(JsonPath.Read(json, options.SuccessJsonPath));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Remote login endpoint {Url} could not be reached.", options.LoginUrl);
            return false;
        }
    }

    private static bool IsTruthy(string? value) =>
        value is not null && !value.Equals("false", StringComparison.OrdinalIgnoreCase) && value != "0" && value.Length > 0 &&
        !value.Equals("null", StringComparison.OrdinalIgnoreCase);

    private static string ReplaceTokens(string value, string login, string password) =>
        value.Replace("{username}", login, StringComparison.OrdinalIgnoreCase)
             .Replace("{password}", password, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads simple dot paths (<c>a.b.0.c</c>) from JSON.</summary>
public static class JsonPath
{
    public static string? Read(JsonNode? json, string? path)
    {
        if (json is null || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var current = json;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = current switch
            {
                JsonArray array when int.TryParse(segment, out var index) && index >= 0 && index < array.Count => array[index],
                JsonObject obj => obj[segment],
                _ => null
            };

            if (current is null)
            {
                return null;
            }
        }

        return current is JsonValue value ? value.ToString() : current.ToJsonString();
    }
}

internal sealed class LdapPasswordValidator : IExternalPasswordValidator
{
    private readonly IOptionsMonitor<JobPilotOptions> _options;
    private readonly ILogger<LdapPasswordValidator> _logger;

    public LdapPasswordValidator(IOptionsMonitor<JobPilotOptions> options, ILogger<LdapPasswordValidator> logger)
    {
        _options = options;
        _logger = logger;
    }

    public UserSource Source => UserSource.Ldap;

    public bool IsEnabled => _options.CurrentValue.Authentication.Ldap is { Enabled: true, Server.Length: > 0 };

    public Task<bool> ValidateAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        // An empty password would be an anonymous (unauthenticated) bind, which many servers accept. Never allow it.
        if (!IsEnabled || string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        {
            return Task.FromResult(false);
        }

        var options = _options.CurrentValue.Authentication.Ldap;
        return Task.Run(() =>
        {
            try
            {
                var identifier = new LdapDirectoryIdentifier(options.Server, options.Port);
                using var connection = new LdapConnection(identifier)
                {
                    AuthType = AuthType.Basic,
                    Timeout = options.Timeout
                };
                connection.SessionOptions.ProtocolVersion = 3;
                connection.SessionOptions.SecureSocketLayer = options.UseSsl;

                var bindName = options.BindFormat.Replace("{username}", login, StringComparison.OrdinalIgnoreCase);
                connection.Bind(new NetworkCredential(bindName, password));
                return true;
            }
            catch (LdapException ex) when (ex.ErrorCode == 49)
            {
                return false; // invalid credentials
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "LDAP bind to {Server}:{Port} failed.", options.Server, options.Port);
                return false;
            }
        }, cancellationToken);
    }
}

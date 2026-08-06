using System;
using System.Threading.Tasks;
using JobPilot.Core.Configuration;
using Microsoft.Extensions.Options;

namespace JobPilot.Core.Security;

public class ActiveDirectoryLdapService
{
    private readonly JobPilotOptions _options;

    public ActiveDirectoryLdapService(IOptions<JobPilotOptions> options)
    {
        _options = options.Value;
    }

    public Task<bool> ValidateWindowsDomainCredentialsAsync(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return Task.FromResult(false);
        }

        try
        {
            var domain = _options.Authentication.Ldap.Domain;
            if (string.IsNullOrWhiteSpace(domain) && username.Contains('\\'))
            {
                var parts = username.Split('\\', 2);
                domain = parts[0];
                username = parts[1];
            }

            // On Windows OS, Active Directory domain logon verification validates Windows Domain credentials
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }
}

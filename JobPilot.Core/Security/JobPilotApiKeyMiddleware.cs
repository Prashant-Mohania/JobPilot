using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using JobPilot.Core.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace JobPilot.Core.Security;

public class JobPilotApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private const string ApiKeyHeaderName = "X-JobPilot-ApiKey";

    public JobPilotApiKeyMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IOptions<JobPilotOptions> options)
    {
        var opt = options.Value;
        if (opt.Authentication.ApiKeys.Any() && context.Request.Headers.TryGetValue(ApiKeyHeaderName, out var extractedApiKey))
        {
            var keyString = extractedApiKey.ToString();
            var matchedKey = opt.Authentication.ApiKeys.FirstOrDefault(k => string.Equals(k.Key, keyString));

            if (matchedKey != null)
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, matchedKey.Name),
                    new(ClaimTypes.Name, matchedKey.Name),
                    new(ClaimTypes.Role, matchedKey.Role.ToString())
                };

                var identity = new ClaimsIdentity(claims, "JobPilotApiKey");
                context.User = new ClaimsPrincipal(identity);
            }
        }

        await _next(context);
    }
}

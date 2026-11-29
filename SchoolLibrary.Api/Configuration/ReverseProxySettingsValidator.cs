using System.Net;
using Microsoft.Extensions.Options;

namespace SchoolLibrary.Api.Configuration;

public sealed class ReverseProxySettingsValidator : IValidateOptions<ReverseProxySettings>
{
    public ValidateOptionsResult Validate(string? name, ReverseProxySettings options)
    {
        if (!options.Enabled) return ValidateOptionsResult.Success;
        if (options.KnownProxies is null || options.KnownProxies.Any(value => !IPAddress.TryParse(value, out _)))
            return ValidateOptionsResult.Fail("ReverseProxy:KnownProxies must contain valid IP addresses.");
        if (!options.TrustAllProxies && options.KnownProxies.Length == 0)
            return ValidateOptionsResult.Fail("Enable ReverseProxy only with explicit KnownProxies or an intentional TrustAllProxies setting for an isolated ingress.");
        return ValidateOptionsResult.Success;
    }
}

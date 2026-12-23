using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>Signs machines in with their key. It is only accepted by the machine hub, not by the rest of the site.</summary>
    public class MachineKeyAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, MachineKeys keys)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "MachineKey";

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            const string prefix = "Bearer ";
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return AuthenticateResult.NoResult();

            if (await keys.VerifyAsync(header[prefix.Length..].Trim()) is not { } machine)
                return AuthenticateResult.Fail("Unknown machine or wrong key.");

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, machine.Id)], SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }
    }
}

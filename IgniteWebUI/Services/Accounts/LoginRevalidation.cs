using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>Signs a user out of pages that are already open when they are removed or get a new password.</summary>
    public class LoginRevalidation(ILoggerFactory loggers, AccountService accounts) : RevalidatingServerAuthenticationStateProvider(loggers)
    {
        protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(30);

        protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct) =>
            accounts.IsCurrentAsync(state.User);
    }
}

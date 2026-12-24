using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>
    /// Signs a user out of pages that are already open when they are removed or get a new password. That happens at once.
    /// Looking every now and then is for what another program did, such as resetting a password.
    /// </summary>
    public class LoginRevalidation : RevalidatingServerAuthenticationStateProvider
    {
        private readonly AccountService _accounts;

        public LoginRevalidation(ILoggerFactory loggers, AccountService accounts) : base(loggers)
        {
            _accounts = accounts;
            accounts.LoginsEnded += OnLoginsEnded;
        }

        protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(30);

        protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct) =>
            _accounts.IsCurrentAsync(state.User);

        protected override void Dispose(bool disposing)
        {
            _accounts.LoginsEnded -= OnLoginsEnded;
            base.Dispose(disposing);
        }

        private void OnLoginsEnded(int userId)
        {
            // While a page is first loaded there is no login here yet, and its cookie was just checked.
            Task<AuthenticationState> state;
            try
            {
                state = GetAuthenticationStateAsync();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (state.IsCompletedSuccessfully && AccessService.CallerOf(state.Result.User).UserId == userId)
                SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));
        }
    }
}

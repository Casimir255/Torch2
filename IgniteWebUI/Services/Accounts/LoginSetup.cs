using System.Security.Claims;
using System.Threading.RateLimiting;
using IgniteAPI.Machines;
using IgniteWebUI.Configs;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IgniteWebUI.Services.Accounts
{
    /// <summary>
    /// Login for people and keys for machines. Every address needs a signed-in user unless it says otherwise.
    /// </summary>
    public static class LoginSetup
    {
        /// <summary>Limits how often one address can guess a password or a code.</summary>
        public const string RateLimit = "login";

        private const string StampClaim = "stamp";

        public static void AddLogin(this IServiceCollection services)
        {
            services.AddSingleton<AccountService>();
            services.AddSingleton<AccessService>();
            services.AddSingleton<HistoryService>();
            services.AddScoped<MyAccess>();
            services.AddScoped<CurrentPage>();
            services.AddSingleton<PermissionCatalog>();
            services.AddSingleton<SetupCode>();
            services.AddCascadingAuthenticationState();
            services.AddScoped<AuthenticationStateProvider, LoginRevalidation>();

            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Cookie.Name = "Torch2.Login";
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.LoginPath = "/login";
                    options.SlidingExpiration = true;
                    options.Events.OnSigningIn = context =>
                    {
                        context.Properties.ExpiresUtc = context.Properties.IssuedUtc + LoginLength(context.HttpContext);
                        return Task.CompletedTask;
                    };
                    options.Events.OnValidatePrincipal = async context =>
                    {
                        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
                        if (await accounts.IsCurrentAsync(context.Principal) && UseCurrentLength(context))
                            return;
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync();
                    };
                    options.Events.OnRedirectToLogin = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/api"))
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        else
                            context.Response.Redirect(context.RedirectUri);
                        return Task.CompletedTask;
                    };
                })
                .AddScheme<AuthenticationSchemeOptions, MachineKeyAuthentication>(MachineKeyAuthentication.SchemeName, null);

            services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (context, ct) =>
                    await context.HttpContext.Response.WriteAsync("Too many attempts. Wait a minute and try again.", ct);
                options.AddPolicy(RateLimit, http => HttpMethods.IsPost(http.Request.Method)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        http.Connection.RemoteIpAddress?.ToString() ?? "",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) })
                    : RateLimitPartition.GetNoLimiter(""));
            });
        }

        public static void MapLogin(this WebApplication app)
        {
            app.MapPost("/logout", async (HttpContext http, [FromForm] string? returnUrl) =>
            {
                await http.SignOutAsync();
                return Results.LocalRedirect("/login");
            });

            app.MapPost(MachineProtocol.EnrollPath, async (EnrollRequest request, MachineKeys keys) =>
                    await keys.EnrollAsync(request) is { } enrolled
                        ? Results.Json(enrolled, MachineProtocol.JsonOptions)
                        : Results.BadRequest())
                .AllowAnonymous()
                .RequireRateLimiting(RateLimit);
        }

        private static TimeSpan LoginLength(HttpContext http) =>
            TimeSpan.FromDays(Math.Clamp(http.RequestServices.GetRequiredService<IgniteWebUICfg>().LoginDays, 1, 365));

        /// <summary>Makes a changed length count for logins from before it too. Returns false when one is over by now.</summary>
        private static bool UseCurrentLength(CookieValidatePrincipalContext context)
        {
            var expires = context.Properties.IssuedUtc + LoginLength(context.HttpContext);
            if (expires == context.Properties.ExpiresUtc)
                return true;

            context.Properties.ExpiresUtc = expires;
            context.ShouldRenew = true;
            return expires > DateTimeOffset.UtcNow;
        }

        public static Task SignInAsync(this HttpContext http, User user)
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Name),
                new Claim(StampClaim, user.SecurityStamp)
            ], CookieAuthenticationDefaults.AuthenticationScheme);
            return http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
        }

        /// <summary>False once the user was removed or got a new password.</summary>
        public static async Task<bool> IsCurrentAsync(this AccountService accounts, ClaimsPrincipal? principal) =>
            int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            && await accounts.FindAsync(id) is { } user
            && user.SecurityStamp == principal!.FindFirstValue(StampClaim);
    }
}

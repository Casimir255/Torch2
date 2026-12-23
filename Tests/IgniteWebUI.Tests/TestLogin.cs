using System.Security.Claims;
using Bunit;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace IgniteWebUI.Tests;

internal static class TestLogin
{
    public const string Password = "correct horse battery";

    /// <summary>Creates a user on the website and shows the test's pages to them. The first one is the owner.</summary>
    public static async Task<int> SignInAsync(this BunitContext browser, WebApplication app, string name = "Garrison")
    {
        var (user, problem) = await app.Services.GetRequiredService<AccountService>().CreateAsync(Caller.Website, name, Password);
        if (user == null)
            throw new InvalidOperationException(problem);

        var login = browser.AddAuthorization();
        login.SetAuthorized(name);
        login.SetClaims(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        browser.Services.AddSingleton(app.Services.GetRequiredService<AccessService>());
        browser.Services.AddSingleton(app.Services.GetRequiredService<HistoryService>());
        browser.Services.AddSingleton(app.Services.GetRequiredService<InstanceManager>());
        browser.Services.AddScoped<MyAccess>();
        return user.Id;
    }
}

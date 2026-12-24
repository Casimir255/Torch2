using Bunit;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using IgniteAPI.Machines;
using IgniteWebUI.Components;
using IgniteWebUI.Components.Settings;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Website;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>Backups of the website, its secure address, how long logins last, and the visitor's clock.</summary>
public sealed partial class WebsiteSettingsTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-website-").FullName;
    private readonly List<string> _signers = [];
    private readonly List<WebApplication> _apps = [];

    private string Data => Path.Combine(_folder, "Data");

    private static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
        ForgetSigners();
    }

    private void ForgetSigners()
    {
        if (_signers.Count == 0)
            return;
        using var store = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        foreach (var found in _signers.SelectMany(s => store.Certificates.Find(X509FindType.FindByThumbprint, s, false)))
            store.Remove(found);
    }

    private IgniteWebUICfg Config(string? folder = null) => new() { filePath = Path.Combine(folder ?? _folder, "IgniteWebUI.yml"), Network = { UseHttpsRedirection = false } };

    private async Task<WebApplication> StartAsync(IgniteWebUICfg config, string? data = null, string urls = "http://127.0.0.1:0")
    {
        var app = await Program.CreateAppAsync([$"--urls={urls}", "--applicationName=IgniteWebUI"], config, data ?? Data);
        _apps.Add(app);
        await app.StartAsync(Ct);
        return app;
    }

    private static HttpClient Browser(string url) =>
        new(new HttpClientHandler { AllowAutoRedirect = false, ServerCertificateCustomValidationCallback = (_, _, _, _) => true }) { BaseAddress = new Uri(url) };

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient browser)
    {
        var html = await browser.GetStringAsync("/login", Ct);
        var fields = HiddenInput().Matches(html).ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
        fields["Form.Name"] = "Garrison";
        fields["Form.Password"] = Password;
        return await browser.PostAsync("/login", new FormUrlEncodedContent(fields), Ct);
    }

    [GeneratedRegex("""<input type="hidden" name="([^"]+)" value="([^"]*)"\s*/?>""")]
    private static partial Regex HiddenInput();

    private static async Task<bool> IsSignedInAsync(HttpClient browser) => (await browser.GetAsync("/settings", Ct)).StatusCode == HttpStatusCode.OK;

    private static async Task<int> CreateUserAsync(WebApplication app) => (await app.Services.GetRequiredService<AccountService>().CreateAsync(Caller.Website, "Garrison", Password)).User!.Id;

    // Backups

    [Fact]
    public async Task Backup_BringsAWebsiteBack()
    {
        var config = Config();
        config.PanelName = "Mine";
        config.Save();
        var app = await StartAsync(config);
        await CreateUserAsync(app);
        await File.WriteAllTextAsync(Path.Combine(Data, "dashboard_home.json"), "[]", Ct);
        Assert.Null(app.Services.GetRequiredService<WebsiteCertificate>().Save([Pfx(Certificate())], ""));

        using var browser = Browser(app.Urls.Single());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(WebsiteBackupDownloads.NewLink, Ct)).StatusCode);
        await SignInAsync(browser);
        var response = await browser.GetAsync(WebsiteBackupDownloads.NewLink, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("Torch2-website-", response.Content.Headers.ContentDisposition!.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName!.Trim('"'));

        var restored = Path.Combine(_folder, "restored");
        using (var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(Ct)))
        {
            Assert.Equal(["Data/Torch2.db", "Data/dashboard_home.json", "IgniteWebUI.yml"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            zip.ExtractToDirectory(restored);
        }

        // The download leaves nothing behind.
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "Backups")));

        var again = IgniteWebUICfg.LoadYaml(Path.Combine(restored, "IgniteWebUI.yml"));
        Assert.Equal("Mine", again.PanelName);
        var other = await StartAsync(again, Path.Combine(restored, "Data"));
        using var second = Browser(other.Urls.Single());
        await SignInAsync(second);
        Assert.True(await IsSignedInAsync(second));
    }

    [Fact]
    public async Task DailyBackups_KeepTheNewest()
    {
        var app = await StartAsync(Config());
        var clock = new Clock();
        using var backups = new WebsiteBackups(Data, Config(), clock, NullLogger<WebsiteBackups>.Instance);
        for (var day = 0; day < WebsiteBackups.Kept + 2; day++)
        {
            Assert.True(await backups.MakeDailyAsync(Ct));
            Assert.False(await backups.MakeDailyAsync(Ct));
            clock.Now += TimeSpan.FromDays(1);
        }

        var kept = backups.List();
        Assert.Equal(WebsiteBackups.Kept, kept.Count);
        Assert.Equal(clock.Now.UtcDateTime.AddDays(-1), kept[0].CreatedUtc);
        Assert.Null(backups.Problem);

        using (var file = backups.Open(kept[0].Name))
            Assert.NotNull(file);
        Assert.Null(backups.Open("../Torch2.db"));
        Assert.Equal(WebsiteBackups.Kept, Directory.GetFiles(Path.Combine(Data, "Backups")).Length);
        await app.StopAsync(Ct);
    }

    [Fact]
    public async Task DailyBackup_SaysWhyItFailed()
    {
        Directory.CreateDirectory(Data);
        using var backups = new WebsiteBackups(Data, Config(), new Clock(), NullLogger<WebsiteBackups>.Instance);
        Assert.False(await backups.MakeDailyAsync(Ct)); // There is no database.
        Assert.NotNull(backups.Problem);
        Assert.Empty(backups.List());
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // The secure address

    private static X509Certificate2 Certificate(string name = "panel.example.com", int days = 90, X509Certificate2? signer = null)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var from = DateTimeOffset.UtcNow.AddDays(-100);
        var until = DateTimeOffset.UtcNow.AddDays(days);
        if (name.StartsWith("Signer"))
        {
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            return request.CreateSelfSigned(from, until.AddDays(1));
        }

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        if (signer == null)
            return request.CreateSelfSigned(from, until);
        using var signed = request.Create(signer, from, until, [1, 2, 3, 4]);
        return signed.CopyWithPrivateKey(key);
    }

    private static byte[] Pfx(X509Certificate2 certificate, string password = "") => certificate.Export(X509ContentType.Pfx, password);

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    private static string KeyOf(X509Certificate2 certificate) => certificate.GetRSAPrivateKey()!.ExportPkcs8PrivateKeyPem();

    [Fact]
    public void Certificate_IsCheckedBeforeItIsUsed()
    {
        var store = new WebsiteCertificate(Data, NullLogger.Instance);
        using var good = Certificate();
        using var expired = Certificate(days: -1);

        Assert.Contains("password", store.Save([Pfx(good, "secret")], "wrong"));
        Assert.Contains("can't be read", store.Save([Text("nonsense")], ""));
        Assert.Contains("key is missing", store.Save([Text(good.ExportCertificatePem())], ""));
        Assert.Contains("expired", store.Save([Pfx(expired)], ""));
        Assert.Null(store.Current);
        Assert.False(store.TryOpen(0));

        Assert.Null(store.Save([Pfx(good, "secret")], "secret"));
        Assert.Equal(["panel.example.com"], WebsiteCertificate.Names(store.Current!));

        // The next start finds it, until it is removed.
        Assert.Equal(good.Thumbprint, new WebsiteCertificate(Data, NullLogger.Instance).Current!.Thumbprint);
        store.Remove();
        Assert.Null(new WebsiteCertificate(Data, NullLogger.Instance).Current);
    }

    [Fact]
    public void Certificate_CanBeTextFilesInAnyOrder()
    {
        // Windows keeps signers in the user's certificates, and can't choose anymore after many with the same name.
        using var signer = Certificate($"Signer {Guid.NewGuid():N}");
        _signers.Add(signer.Thumbprint);
        using var own = Certificate(signer: signer);
        var chain = Text(own.ExportCertificatePem() + "\n" + signer.ExportCertificatePem());
        var store = new WebsiteCertificate(Data, NullLogger.Instance);
        Assert.Null(store.Save([Text(KeyOf(own)), chain], ""));
        Assert.Equal(own.Thumbprint, store.Current!.Thumbprint);

        var encrypted = own.GetRSAPrivateKey()!.ExportEncryptedPkcs8PrivateKeyPem("secret", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000));
        Assert.NotNull(store.Save([chain, Text(encrypted)], "wrong"));
        Assert.Null(store.Save([chain, Text(encrypted)], "secret"));

        using var other = Certificate();
        Assert.NotNull(store.Save([chain, Text(KeyOf(other))], ""));
    }

    [Fact]
    public void SecureAddress_StaysClosedWhenThePortCantBeUsed()
    {
        var store = new WebsiteCertificate(Data, NullLogger.Instance);
        using var good = Certificate();
        Assert.Null(store.Save([Pfx(good)], ""));
        Assert.False(store.TryOpen(70000));
        Assert.Null(store.OpenPort);
    }

    [Fact]
    public async Task SecureAddress_UsesTheCertificateAndItsReplacement()
    {
        using var first = Certificate();
        using var second = Certificate("other.example.com");
        Assert.Null(new WebsiteCertificate(Data, NullLogger.Instance).Save([Pfx(first)], ""));

        var config = Config();
        var app = await StartAsync(config, urls: "http://127.0.0.1:0;https://127.0.0.1:0");
        await CreateUserAsync(app);
        var plain = app.Urls.Single(u => u.StartsWith("http:"));
        var secure = app.Urls.Single(u => u.StartsWith("https:"));

        Assert.Equal(first.Thumbprint, await ThumbprintAsync(secure));
        using var browser = Browser(secure);
        await SignInAsync(browser);
        Assert.True(await IsSignedInAsync(browser));

        Assert.Null(app.Services.GetRequiredService<WebsiteCertificate>().Save([Pfx(second)], ""));
        Assert.Equal(second.Thumbprint, await ThumbprintAsync(secure));

        // Turning it on works at once, but not for machines or for this computer.
        using var visitor = Browser(plain);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/login", Ct)).StatusCode);
        config.Network.UseHttpsRedirection = true;
        var sent = await visitor.GetAsync("/login", Ct);
        Assert.Equal(HttpStatusCode.TemporaryRedirect, sent.StatusCode);
        Assert.Equal(new Uri(secure + "/login"), sent.Headers.Location);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsync(MachineProtocol.HubPath + "/negotiate", null, Ct)).StatusCode);
        visitor.DefaultRequestHeaders.Host = $"localhost:{new Uri(plain).Port}";
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/login", Ct)).StatusCode);
    }

    [Fact]
    public async Task HttpsPanel_OnlySendsPeopleToAnAddressThatWorks()
    {
        var config = Config();
        config.Network.UseHttpsRedirection = true; // Old settings files have it on, without an address to send people to.
        var store = new WebsiteCertificate(Data, NullLogger.Instance);
        using var good = Certificate();
        var app = await StartAsync(Config());

        await UseAsync(store, "http://panel.example.com/", async page =>
        {
            page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(Pfx(good, "secret"), "panel.pfx"));
            await page.WaitForElement("input[type=password]").ChangeAsync("wrong");
            await Button(page, "Use certificate").ClickAsync();
            page.WaitForAssertion(() => Assert.Contains("Check the password", page.Markup));
            await page.Find("input[type=password]").ChangeAsync("secret");
            await Button(page, "Use certificate").ClickAsync();
            page.WaitForAssertion(() => Assert.Contains("Restart the website to open https://panel.example.com:7443", page.Markup));
            Assert.Empty(page.FindAll("input[type=checkbox]"));
        });
        Assert.False(config.Network.UseHttpsRedirection);
        Assert.False(IgniteWebUICfg.LoadYaml(config.filePath!).Network.UseHttpsRedirection);

        // After a restart. The port isn't opened here, because that would listen on the whole network.
        typeof(WebsiteCertificate).GetProperty(nameof(WebsiteCertificate.OpenPort))!.SetValue(store, 7443);
        await UseAsync(store, "http://panel.example.com/", page =>
        {
            Assert.True(page.Find("input[type=checkbox]").HasAttribute("disabled"));
            Assert.Contains("href=\"https://panel.example.com:7443\"", page.Markup);
            return Task.CompletedTask;
        });
        await UseAsync(store, "https://panel.example.com:7443/", page => page.Find("input[type=checkbox]").ChangeAsync(true));
        Assert.True(config.Network.UseHttpsRedirection);

        async Task UseAsync(WebsiteCertificate certificate, string address, Func<IRenderedComponent<HttpsPanel>, Task> use)
        {
            await using var browser = new BunitContext();
            browser.JSInterop.Mode = JSRuntimeMode.Loose;
            browser.Services.AddMudServices();
            browser.Services.AddSingleton(certificate).AddSingleton(config);
            await browser.SignInAsync(app);
            browser.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo(address);
            browser.Render<MudPopoverProvider>();
            await use(browser.Render<HttpsPanel>());
        }

        static AngleSharp.Dom.IElement Button(IRenderedComponent<HttpsPanel> page, string text) => page.FindAll("button").Single(b => b.TextContent.Trim() == text);
    }

    private static async Task<string> ThumbprintAsync(string url)
    {
        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync("127.0.0.1", new Uri(url).Port, Ct);
        await using var stream = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
        await stream.AuthenticateAsClientAsync("panel.example.com");
        return stream.RemoteCertificate!.GetCertHashString();
    }

    // Logins

    [Fact]
    public async Task SignOutEverywhere_KeepsThePassword()
    {
        var app = await StartAsync(Config());
        var id = await CreateUserAsync(app);
        using var first = Browser(app.Urls.Single());
        using var second = Browser(app.Urls.Single());
        await SignInAsync(first);
        await SignInAsync(second);
        Assert.True(await IsSignedInAsync(first) && await IsSignedInAsync(second));

        await app.Services.GetRequiredService<AccountService>().SignOutEverywhereAsync(Caller.Website, id);
        Assert.False(await IsSignedInAsync(first) || await IsSignedInAsync(second));
        await SignInAsync(first);
        Assert.True(await IsSignedInAsync(first));
    }

    [Fact]
    public async Task LoginLength_CountsForLoginsFromBeforeItToo()
    {
        var config = Config();
        config.LoginDays = 30;
        var app = await StartAsync(config);
        await CreateUserAsync(app);
        using var browser = Browser(app.Urls.Single());

        AssertDays(30, await SignInAsync(browser));
        Assert.False((await browser.GetAsync("/settings", Ct)).Headers.Contains("Set-Cookie"));
        config.LoginDays = 1;
        AssertDays(1, await browser.GetAsync("/settings", Ct));
        Assert.True(await IsSignedInAsync(browser));

        static void AssertDays(int days, HttpResponseMessage response)
        {
            var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("Torch2.Login="));
            var expires = DateTimeOffset.Parse(Regex.Match(cookie, "expires=([^;]+)").Groups[1].Value);
            Assert.Equal(days, (expires - DateTimeOffset.UtcNow).TotalDays, 0.01);
        }
    }

    // Clocks

    [Fact]
    public void VisitorTime_UsesTheVisitorsZone()
    {
        var utc = new DateTime(2026, 12, 23, 23, 30, 0, DateTimeKind.Utc);
        var time = new VisitorTime();
        time.Use("Asia/Tokyo");
        Assert.Equal("2026-12-24 08:30", time.Exact(utc));
        Assert.Equal("2026-12-24 08:30", time.Exact(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified)));
        Assert.Equal("2026-12-24 08:30", time.Exact(utc.ToLocalTime()));

        // Wrong names change nothing.
        foreach (var name in new[] { null, "", "Nowhere/Special", "../../etc/passwd", "/etc/passwd" })
            time.Use(name);
        Assert.Equal("2026-12-24 08:30", time.Exact(utc));
    }
}

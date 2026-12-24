using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Utils.Plugins;
using Torch2.Utils.Services;
using Microsoft.CSharp;
using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Torch2.PluginsAPI;
using Xunit;

namespace Torch2.SE1.Tests
{
    public sealed class PluginHostTests : IDisposable
    {
        private const string ExampleId = "welcome";

        private static readonly Player Ann = new(1, "Ann", PlayerRank.Admin);
        private static readonly Player Bob = new(2, "Bob Smith", PlayerRank.Player);

        private readonly DirectoryInfo _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Torch2Tests_" + Guid.NewGuid().ToString("N")));
        private readonly FakeGame _game;

        public PluginHostTests()
        {
            _game = new FakeGame(Path.Combine(_folder.FullName, "server"));
            Directory.CreateDirectory(_game.DataFolder);
        }

        public void Dispose()
        {
            try
            {
                TestFolder.Delete(_folder.FullName);
            }
            catch (UnauthorizedAccessException)
            {
                // Windows keeps loaded libraries until the tests end.
            }
        }

        /// <summary>Verifies the example: it starts, describes itself for the website, and greets with the saved settings.</summary>
        [Fact]
        public async Task Example_GreetsPlayers_WithTheSettingsFromTheWebsite()
        {
            var host = await StartAsync(Example());
            host.WorldLoaded();
            host.PlayerJoined(Bob);
            Assert.Equal("Bob Smith: Welcome to the server, Bob Smith!", _game.Chat.Single());

            var description = JsonSerializer.Deserialize<PluginDescription>(File.ReadAllText(InData(PluginDescription.FileName)), MachineProtocol.JsonOptions)!;
            Assert.Equal("Visits", Assert.Single(description.Pages).Title);
            Assert.Equal(new[] { "firstGreeting", "greeting", "author", "everyone" }, description.Settings.Select(s => s.Key));

            host.SaveSettings(Settings(("greeting", "Hi {name}, {visits}"), ("everyone", true)));
            host.PlayerJoined(Bob);
            Assert.Equal("everyone: Hi Bob Smith, 2", _game.Chat.Last());
            Assert.Throws<PluginException>(() => host.SaveSettings(Settings(("author", ""))));

            // An empty text stays empty instead of turning into the default again.
            host.SaveSettings(Settings(("greeting", "")));
            host = await StartAsync(Example());
            host.PlayerJoined(Bob);
            Assert.Equal(2, _game.Chat.Count);
        }

        /// <summary>
        /// Verifies the example that agents copy from skills/torch2-plugin: it loads, takes settings from the website,
        /// answers commands and shows its page. When this has to change, the text of the skill probably has to as well.
        /// </summary>
        [Fact]
        public async Task SkillExample_LoadsWithoutWarnings_AndDoesWhatTheSkillSays()
        {
            const string id = "reminders";
            var assembly = typeof(RemindersPlugin.RemindersPlugin).Assembly.Location;
            var host = await StartAsync(new PluginToLoad { Id = id, Name = "Reminders", Version = "1.0.0", Assembly = assembly, Permissions = { new PluginPermission { Id = "send", Name = "Send" } } });
            var report = Assert.Single(host.Reports);
            Assert.Null(report.Problem);
            host.WorldLoaded();

            host.SaveSettings(Settings(id, ("message", "Hello"), ("minutes", 5)));
            Assert.Throws<PluginException>(() => host.SaveSettings(Settings(id, ("minutes", 0))));
            Assert.True(host.ChatReceived(Bob, "!reminder next", "Global"));
            Assert.Contains("The next reminder comes at", _game.Chat.Single());
            Assert.True(host.ChatReceived(Bob, "!reminder send", "Global"));
            Assert.Contains("aren't allowed", _game.Chat.Last());
            Assert.Equal("Sent.", await host.RunConsoleCommandAsync("reminder send"));
            Assert.Equal("everyone: Hello", _game.Chat.Last());

            var page = await host.OpenPageAsync(new PageRequest { PluginId = id, PageId = "RemindersPage" });
            Assert.Equal("Reminders", page.Title);
            Assert.Contains(page.Blocks, b => b.Kind == PageBlockKind.Buttons);
            page = await host.OpenPageAsync(new PageRequest { PluginId = id, PageId = "RemindersPage", User = new PluginUser { Name = "Vic", MayUsePages = true } });
            Assert.DoesNotContain(page.Blocks, b => b.Kind == PageBlockKind.Buttons);
            host.SaveSettings(Settings(id, ("message", "")));
            Assert.Contains("There is no message", await host.RunConsoleCommandAsync("reminder send"));
            host.WorldClosing();
            host.Close();

            // The build of the example also makes the package that people upload.
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "skills")))
                root = root.Parent!;
            using var package = File.OpenRead(Path.Combine(root.FullName, "skills", "torch2-plugin", "assets", "RemindersPlugin", "bin", "RemindersPlugin.zip"));
            var manifest = PluginPackage.Read(package);
            Assert.Equal(id, manifest.Id);
            Assert.Equal("send", Assert.Single(manifest.Permissions).Id);
        }

        /// <summary>Verifies ranks, arguments and answers of commands in the game's chat, and that others don't see them.</summary>
        [Fact]
        public async Task ChatCommands_CheckRank_AndAnswerTheirCaller()
        {
            var host = await StartAsync(Example());
            host.WorldLoaded();
            _game.Online.AddRange(new[] { Ann, Bob });

            Assert.True(host.ChatReceived(Bob, "!welcome say hi", "Global"));
            Assert.Equal("Bob Smith: You aren't allowed to use this command.", _game.Chat.Single());

            Assert.True(host.ChatReceived(Ann, "!welcome say hello to \"all\" of you", "Global"));
            Assert.Equal("everyone: hello to all of you", _game.Chat.Last());

            Assert.True(host.ChatReceived(Bob, "!welcome top x", "Global"));
            Assert.Contains("isn't a number", _game.Chat.Last());
            Assert.True(host.ChatReceived(Bob, "!help", "Global"));
            Assert.Contains("!welcome top [count] - Who was here most often", _game.Chat.Last());
            Assert.DoesNotContain("welcome say", _game.Chat.Last());
            Assert.True(host.ChatReceived(Bob, "!nothing", "Global"));
            Assert.Contains("no such command", _game.Chat.Last());

            // Not commands, so everyone gets them.
            Assert.False(host.ChatReceived(Bob, "!!!", "Global"));
            Assert.False(host.ChatReceived(Bob, "hello", "Global"));

            Assert.Equal("0 players were here.", await host.RunConsoleCommandAsync("welcome visits"));
        }

        /// <summary>Verifies that a page shows its values, and that its buttons and forms find their code.</summary>
        [Fact]
        public async Task Page_ShowsValues_AndRunsButtonsAndForms()
        {
            var host = await StartAsync(Example());
            host.PlayerJoined(Bob);

            var page = await host.OpenPageAsync(new PageRequest { PluginId = ExampleId, PageId = "VisitsPage" });
            Assert.Equal("Visits", page.Title);
            Assert.Equal(new[] { PageBlockKind.Values, PageBlockKind.Heading, PageBlockKind.Table, PageBlockKind.Form }, page.Blocks.Select(b => b.Kind));
            var row = Assert.Single(page.Blocks[2].Rows);
            Assert.Equal(new[] { "Bob Smith", "1" }, row.Cells);

            var form = page.Blocks[3].Buttons.Single();
            await Assert.ThrowsAsync<PluginException>(() => Press(form));
            Assert.Equal("Sent.", (await Press(form, ("text", "Hello"))).Message);
            Assert.Equal("everyone: Hello", _game.Chat.Last());

            var forget = row.Buttons.Single();
            Assert.True(forget.Destructive);
            var after = await Press(forget);
            Assert.Equal("Forgot Bob Smith.", after.Message);
            Assert.Empty(after.Page.Blocks[2].Rows);
            Assert.Contains("isn't there any more", (await Assert.ThrowsAsync<PluginException>(() => Press(forget))).Message);

            Task<PageActionResult> Press(PageButton button, params (string, object)[] values) => host.RunPageActionAsync(new PageActionRequest
            {
                PluginId = ExampleId, PageId = "VisitsPage", ButtonId = button.Id, Values = Settings(values).Values
            });
        }

        /// <summary>Verifies that somebody only gets the pages, buttons and calls of a plugin that their roles allow.</summary>
        [Fact]
        public async Task Permissions_DecideWhatSomebodyGets()
        {
            var plugin = Compile("votes", @"
                [Page(""Votes"", Permission = ""view"")]
                public class Votes : ServerPage
                {
                    public override void Build(PageBuilder page)
                    {
                        page.Text(page.User.Name);
                        if (page.User.Can(""reset"")) page.Button(""Reset"", () => ""Done"");
                    }
                }
                [Page(""Open"")]
                public class Open : ServerPage { public override void Build(PageBuilder page) { } }
                public class P : ServerPlugin
                {
                    public P(IWebsite web)
                    {
                        web.OnCall<int, int>(""open"", n => Task.FromResult(n));
                        web.OnCall<int, string>(""reset"", ""reset"", (n, user) => Task.FromResult(user.Name));
                    }
                }");
            plugin.Permissions.AddRange(new[] { "view", "reset" }.Select(id => new PluginPermission { Id = id, Name = id }));
            var wrong = Compile("wrong", @"[Page(""Votes"", Permission = ""typo"")] public class V : ServerPage { public override void Build(PageBuilder page) { } }");
            var host = await StartAsync(plugin, wrong);
            Assert.Contains("'typo'", host.Reports[1].Problem);

            var viewer = new PluginUser { Name = "Vic", Permissions = { "view" } };
            var page = await Open("Votes", viewer);
            Assert.Equal("Vic", Assert.Single(page.Blocks).Text);
            await Assert.ThrowsAsync<PluginException>(() => Open("Open", viewer));
            await Assert.ThrowsAsync<PluginException>(() => Press(viewer));
            await Assert.ThrowsAsync<PluginException>(() => Call("reset", viewer));
            await Assert.ThrowsAsync<PluginException>(() => Call("open", viewer));

            var reset = new PluginUser { Name = "Rae", Permissions = { "view", "reset" } };
            Assert.Equal("Done", (await Press(reset)).Message);
            Assert.Equal("Rae", await Call("reset", reset));

            var pages = new PluginUser { Name = "Pat", MayUsePages = true };
            await Open("Open", pages);
            Assert.Equal(1, await Call("open", pages));
            await Assert.ThrowsAsync<PluginException>(() => Open("Votes", pages));

            Assert.Equal(2, (await Open("Votes", new PluginUser { Name = "Admin", MayDoEverything = true })).Blocks.Count);

            Task<PageModel> Open(string id, PluginUser user) => host.OpenPageAsync(new PageRequest { PluginId = "votes", PageId = id, User = user });
            Task<PageActionResult> Press(PluginUser user) =>
                host.RunPageActionAsync(new PageActionRequest { PluginId = "votes", PageId = "Votes", ButtonId = "button/Reset", User = user });
            Task<object?> Call(string name, PluginUser user) =>
                host.CallAsync(new PluginCall { PluginId = "votes", Name = name, Payload = JsonSerializer.SerializeToElement(1), User = user });
        }

        /// <summary>Verifies that a broken plugin doesn't stop the others, unless the server requires it.</summary>
        [Fact]
        public async Task BrokenPlugin_IsReported_AndOnlyStopsTheServerWhenRequired()
        {
            var broken = Compile("broken", "public class P : ServerPlugin { protected override Task StartingAsync() { throw new Exception(\"No luck\"); } }");
            var needsBroken = Compile("needs", "public class P : ServerPlugin { }");
            needsBroken.Dependencies.Add("broken");

            var host = await StartAsync(broken, needsBroken, Example());
            Assert.Equal(new[] { "No luck", "It needs the plugin broken, which didn't load.", null }, host.Reports.Select(r => r.Problem));

            broken.Required = true;
            Assert.Contains("broken is required", (await Assert.ThrowsAsync<PluginException>(() => StartAsync(broken, Example()))).Message);
        }

        /// <summary>Verifies that plugins can share objects, and that an error in one doesn't keep an event from the others.</summary>
        [Fact]
        public async Task Plugins_ShareServices_AndErrorsStayWithTheirPlugin()
        {
            var first = Compile("first", @"
                public interface ICounter { int Next(); }
                [PluginService(As = typeof(ICounter), Shared = true)] public class Counter : ICounter { int _n; public int Next() { return ++_n; } }
                public class P : ServerPlugin
                {
                    public P(IChat chat, ICounter counter) { counter.Next(); chat.Received += m => { throw new Exception(); }; }
                    protected override void WorldLoaded() { throw new Exception(); }
                }");
            var second = Compile("second", @"
                public class P2 : ServerPlugin
                {
                    readonly IChat _chat; readonly ICounter _counter;
                    public P2(IChat chat, ICounter counter, ICommands commands)
                    {
                        _chat = chat; _counter = counter;
                        chat.Received += m => m.Block = m.Text == ""bad"";
                        commands.Unknown += r => r.Handled = r.Text == ""old"";
                        commands.Running += r => { if (r.Text.StartsWith(""stop"")) r.Refusal = ""No""; };
                    }
                    protected override void WorldLoaded() { _chat.Send(""count "" + _counter.Next()); }
                }
                [Commands(""stop"")] public class C { [Command("""")] public string Run() { return ""ran""; } }", first);
            second.Dependencies.Add("first");

            var host = await StartAsync(first, second);
            Assert.All(host.Reports, r => Assert.Null(r.Problem));
            host.WorldLoaded();
            Assert.Equal("everyone: count 2", _game.Chat.Single());
            Assert.True(host.ChatReceived(Ann, "bad", "Global"));
            Assert.False(host.ChatReceived(Ann, "good", "Global"));
            Assert.True(host.ChatReceived(Ann, "!old", "Global"));
            Assert.Single(_game.Chat);
            Assert.True(host.ChatReceived(Ann, "!stop", "Global"));
            Assert.Equal("Ann: No", _game.Chat.Last());
        }

        /// <summary>Verifies that every plugin gets the library from its own package, although another one has one with the same name.</summary>
        [Theory]
        [InlineData("1.0.0.0", "2.0.0.0")]
        [InlineData("1.0.0.0", "1.0.0.0")]
        public async Task Plugins_KeepTheirOwnLibraries(string firstVersion, string secondVersion)
        {
            var first = WithLibrary("first", firstVersion, "One");
            var second = WithLibrary("second", secondVersion, "Two");

            var host = await StartAsync(first, second);
            Assert.All(host.Reports, r => Assert.Null(r.Problem));
            Assert.All(host.Reports, r => Assert.Empty(r.Warnings));
            Assert.Equal(new[] { "everyone: One", "everyone: Two" }, _game.Chat);

            PluginToLoad WithLibrary(string id, string version, string method)
            {
                var library = CompileLibrary(id, "Common", version, $"public static class Common {{ public static string {method}() {{ return \"{method}\"; }} }}");
                return Compile(id, $"public class P : ServerPlugin {{ public P(IChat chat) {{ chat.Send(Common.{method}()); }} }}", library);
            }
        }

        /// <summary>Verifies that a plugin uses what the plugin it depends on has, although a copy is in its own package.</summary>
        [Theory]
        [InlineData("1.1.0.0", "shared")]
        [InlineData("2.0.0.0", "own")]
        public async Task CopiesOfADependency_ArentUsed(string sharedVersion, string usedLibrary)
        {
            const string Money = @"
                public interface IMoney { string Get(); }
                [PluginService(As = typeof(IMoney), Shared = true)] public class Money : IMoney { public string Get() { return Common.From; } }
                public class P : ServerPlugin { }";
            var library = CompileLibrary("economy", "Common", sharedVersion, "public static class Common { public static string From = \"shared\"; }");
            var economy = Compile("economy", Money, library);

            var copy = CompileLibrary("shop", "Common", "1.0.0.0", "public static class Common { public static string From = \"own\"; }");
            File.Copy(economy.Assembly, Path.Combine(Path.GetDirectoryName(copy.Assembly)!, "economy.dll"));
            var shop = Compile("shop", "public class S : ServerPlugin { public S(IMoney money, IChat chat) { chat.Send(money.Get() + \" \" + Common.From); } }", economy, copy);
            shop.Dependencies.Add("economy");

            var host = await StartAsync(economy, shop);
            Assert.All(host.Reports, r => Assert.Null(r.Problem));
            Assert.Equal($"everyone: shared {usedLibrary}", _game.Chat.Single());
        }

        /// <summary>Verifies that the website hears about libraries that are missing or too old, although the plugin loads.</summary>
        [Fact]
        public async Task LibraryProblems_AreWarnings()
        {
            var lost = CompileLibrary("elsewhere", "Lost", "1.0.0.0", "public static class Lost { public static void Run() { } }");
            var missing = Compile("missing", "public class P : ServerPlugin { protected override void WorldLoaded() { Lost.Run(); } }", lost);
            var newer = Compile("newer", "public class P : ServerPlugin { }");
            CompileLibrary("newer", "0Harmony", "99.0.0.0", "");

            var host = await StartAsync(missing, newer);
            Assert.All(host.Reports, r => Assert.Null(r.Problem));
            Assert.Contains("needs Lost 1.0.0.0, which isn't there", Assert.Single(host.Reports[0].Warnings));
            Assert.Contains("brings 0Harmony 99.0.0.0, but the server uses its own", Assert.Single(host.Reports[1].Warnings));
        }

        /// <summary>Verifies that libraries that aren't made for .NET are found where NuGet packages put them, and XML can be read into a plugin's classes.</summary>
        [Fact]
        public async Task NativeLibraries_AndXml_Work()
        {
            var plugin = Compile("native", @"
                public class Data { public int Number { get; set; } }
                public class P : ServerPlugin
                {
                    [System.Runtime.InteropServices.DllImport(""torch2testnative"", EntryPoint = ""GetFileVersionInfoSizeW"", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
                    static extern int GetSize(string file, IntPtr zero);
                    public P(IChat chat)
                    {
                        var xml = new System.Xml.Serialization.XmlSerializer(typeof(Data));
                        var data = (Data)xml.Deserialize(new System.IO.StringReader(""<Data><Number>5</Number></Data>""));
                        chat.Send(data.Number + "" "" + (GetSize(typeof(object).Assembly.Location, IntPtr.Zero) > 0));
                    }
                }");
            var folder = Path.Combine(Path.GetDirectoryName(plugin.Assembly)!, "runtimes", "win-x64", "native");
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), Path.Combine(folder, "torch2testnative.dll"));

            var report = Assert.Single((await StartAsync(plugin)).Reports);
            Assert.Null(report.Problem);
            Assert.Empty(report.Warnings);
            Assert.Equal("everyone: 5 True", _game.Chat.Single());
        }

        /// <summary>Verifies that a change that waits for a restart is reported, and that secrets and wrong values are handled.</summary>
        [Fact]
        public async Task Settings_ReportRestart_AndSurviveWrongValues()
        {
            var plugin = Compile("options", @"
                public enum Mode { Fast, Slow }
                public class S
                {
                    public S() { Mode = Mode.Slow; Size = 5; }
                    [Setting(""Mode"")] public Mode Mode { get; set; }
                    [Setting(""Size"", Min = 1, Max = 9, NeedsRestart = true)] public int Size { get; set; }
                    [Setting(""Key"", Secret = true)] public string Key { get; set; }
                }
                public class P : ServerPlugin
                {
                    public P(ISettings<S> s, IChat chat) { s.Changed += v => chat.Send(v.Mode + "" "" + v.Size + "" "" + v.Key); }
                }");
            Directory.CreateDirectory(Path.GetDirectoryName(InData(PluginDescription.SettingsFile, "options"))!);
            File.WriteAllText(InData(PluginDescription.SettingsFile, "options"), "{ \"size\": 100, \"mode\": \"Fast\" }");

            var host = await StartAsync(plugin);
            Assert.Null(host.Reports.Single().Problem);

            host.SaveSettings(Settings("options", ("key", "abc")));
            Assert.Equal("everyone: Fast 5 abc", _game.Chat.Last());
            Assert.False(host.Reports.Single().NeedsRestart);

            host.SaveSettings(Settings("options", ("size", 7)));
            Assert.Equal("everyone: Fast 7 abc", _game.Chat.Last());
            Assert.True(host.Reports.Single().NeedsRestart);
        }

        /// <summary>Verifies that calls from the website reach the plugin and get its answer.</summary>
        [Fact]
        public async Task WebsiteCalls_GetAnAnswer()
        {
            var plugin = Compile("calls", @"
                public class P : ServerPlugin
                {
                    public P(IWebsite web) { web.OnCall<int, int>(""double"", n => Task.FromResult(n * 2)); web.Publish(""ready"", ""yes""); }
                }");
            var host = await StartAsync(plugin);
            Assert.Equal(ServerEvents.PluginMessage, _game.Sent.Single().Name);
            Assert.Equal(42, await host.CallAsync(new PluginCall { PluginId = "calls", Name = "double", Payload = JsonSerializer.SerializeToElement(21) }));
            await Assert.ThrowsAsync<PluginException>(() => host.CallAsync(new PluginCall { PluginId = "calls", Name = "other" }));
        }

        /// <summary>Verifies that a loader runs plugins of another format, and gets the commands that nobody else knows.</summary>
        [Fact]
        public async Task OtherFormat_RunsInItsLoader_AndSharesCommands()
        {
            var code = Compile("Old.Loader", @"
                public class L : Torch2.API.Plugins.IPluginLoader
                {
                    Torch2.API.Plugins.IPluginLoaderHost _host;
                    public bool ReadsChat { get { return true; } }
                    public Task StartAsync(Torch2.API.Plugins.IPluginLoaderHost host, System.Collections.Generic.IReadOnlyList<Torch2.API.Plugins.PluginToLoad> plugins)
                    {
                        _host = host;
                        foreach (var p in plugins) if (p.Id == ""bad"") p.Problem = ""Too old"";
                        return Task.FromResult(0);
                    }
                    public Task GameStartingAsync() { _host.ShowProgress(""Waiting""); return Task.FromResult(0); }
                    public Task<string> RunConsoleCommandAsync(string command) { return Task.FromResult(command == ""old \""a b\"""" ? ""done"" : null); }
                    public void Close() { _host.Stop(); }
                }", new PluginToLoad { Assembly = typeof(PluginToLoad).Assembly.Location });
            var loaders = _folder.CreateSubdirectory("Loaders");
            File.Copy(code.Assembly, Path.Combine(loaders.CreateSubdirectory("old").FullName, "Old.Loader.dll"));

            var host = await StartAsync(Other("good", "old"), Other("bad", "old"), Other("lost", "unknown"), Example());
            Assert.Equal(new[] { "Example", "good", "bad", "lost" }, host.Reports.Select(r => r.Id == ExampleId ? "Example" : r.Id));
            Assert.Equal(new[] { null, null, "Too old" }, host.Reports.Take(3).Select(r => r.Problem));
            Assert.Contains("isn't installed", host.Reports[3].Problem);
            Assert.True(host.LoaderReadsChat);

            var progress = new List<string>();
            host.Progress += progress.Add;
            await host.GameStartingAsync();
            Assert.Equal(new[] { "Waiting", "Loading the world" }, progress);

            IPluginLoaderHost chat = host;
            Assert.True(chat.ChatReceived(Bob.SteamId, "!welcome say hi", "Global"));
            Assert.False(chat.ChatReceived(Bob.SteamId, "!old", "Global"));
            Assert.Single(_game.Chat);
            Assert.False(chat.ChatReceived(Bob.SteamId, "!help", "Global"));
            Assert.Contains("!welcome top", _game.Chat.Last());

            var commands = new CommandService(null!);
            commands.BuildCLICommands();
            commands.AddPluginCommands(host);
            Assert.Equal("done", await commands.InvokeCLICommand(new[] { "old", "a b" }));
            Assert.DoesNotContain("done", await commands.InvokeCLICommand(new[] { "other" }));

            host.Close();
            Assert.Equal("stop", _game.Chat.Last());
            Assert.False(host.LoaderReadsChat);

            static PluginToLoad Other(string id, string format) => new() { Id = id, Name = id, Version = "1.0.0", Format = format, Assembly = "package.zip" };
        }

        [Fact]
        public async Task OutdatedLoader_SaysWhatToDo()
        {
            var code = Compile("Outdated.Loader", "public class L { }");
            var loaders = _folder.CreateSubdirectory("Loaders");
            File.Copy(code.Assembly, Path.Combine(loaders.CreateSubdirectory("outdated").FullName, "Outdated.Loader.dll"));

            var host = await StartAsync(new PluginToLoad { Id = "a", Name = "A", Version = "1.0.0", Format = "outdated", Assembly = "package.zip" });
            Assert.Contains("from an older version of Torch2", host.Reports.Single().Problem);
            host.Close();
        }

        private async Task<PluginHost> StartAsync(params PluginToLoad[] plugins)
        {
            foreach (var plugin in plugins)
                plugin.Problem = null;
            File.WriteAllText(Path.Combine(_game.DataFolder, PluginLoadList.FileName),
                JsonSerializer.Serialize(new PluginLoadList { Plugins = plugins.ToList() }, MachineProtocol.JsonOptions));
            var host = new PluginHost(_game) { LoaderFolder = Path.Combine(_folder.FullName, "Loaders") };
            await host.StartAsync();
            return host;
        }

        private static PluginToLoad Example() => new()
        {
            Id = ExampleId, Name = "Welcome", Version = "1.0.0", Assembly = typeof(WelcomePlugin.WelcomePlugin).Assembly.Location,
            Permissions = { new PluginPermission { Id = "message", Name = "Write" }, new PluginPermission { Id = "forget", Name = "Forget" } }
        };

        private PluginToLoad Compile(string id, string code, params PluginToLoad[] references)
        {
            var file = Path.Combine(_folder.CreateSubdirectory(id).CreateSubdirectory("server").FullName, id + ".dll");
            var options = new CompilerParameters { OutputAssembly = file };
            options.ReferencedAssemblies.AddRange(new[] { "System.dll", "System.Core.dll", "System.Xml.dll", typeof(ServerPlugin).Assembly.Location, Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "netstandard.dll") });
            options.ReferencedAssemblies.AddRange(references.Select(r => r.Assembly).ToArray());
            using var compiler = new CSharpCodeProvider();
            var result = compiler.CompileAssemblyFromSource(options, "using System; using System.Threading.Tasks; using Torch2.PluginsAPI;\n" + code);
            Assert.Empty(result.Errors.Cast<CompilerError>().Where(e => !e.IsWarning).Select(e => e.ToString()));
            return new PluginToLoad { Id = id, Name = id, Version = "1.0.0", Assembly = file };
        }

        /// <summary>Makes a library in the folder of a plugin.</summary>
        private PluginToLoad CompileLibrary(string plugin, string name, string version, string code)
        {
            var file = Path.Combine(_folder.CreateSubdirectory(plugin).CreateSubdirectory("server").FullName, name + ".dll");
            using var compiler = new CSharpCodeProvider();
            var result = compiler.CompileAssemblyFromSource(new CompilerParameters { OutputAssembly = file }, $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")]\n{code}");
            Assert.Empty(result.Errors.Cast<CompilerError>().Where(e => !e.IsWarning).Select(e => e.ToString()));
            return new PluginToLoad { Assembly = file };
        }

        private string InData(string file, string plugin = ExampleId) => Path.Combine(_game.DataFolder, PluginDescription.Root, plugin, file);

        private static SavePluginSettings Settings(params (string Key, object Value)[] values) => Settings(ExampleId, values);

        private static SavePluginSettings Settings(string plugin, params (string Key, object Value)[] values) => new()
        {
            PluginId = plugin, Values = values.ToDictionary(v => v.Key, v => JsonSerializer.SerializeToElement(v.Value))
        };

        private sealed class FakeGame : IPluginGame
        {
            public FakeGame(string dataFolder) => DataFolder = dataFolder;

            public List<string> Chat { get; } = new();
            public List<Player> Online { get; } = new();
            public List<(string Name, object Payload)> Sent { get; } = new();

            public string ServerId => "id";
            public string ServerName => "Test";
            public string DataFolder { get; }
            public string World => "World";
            public IReadOnlyList<Player> OnlinePlayers => Online;

            public Player GetPlayer(ulong steamId) => steamId == Ann.SteamId ? Ann : Bob;
            public void Stop() => Chat.Add("stop");
            public void SendChat(string message, string author, Player? to) => Chat.Add($"{to?.Name ?? "everyone"}: {message}");
            public Task<T> RunOnGameThreadAsync<T>(Func<T> function) => Task.FromResult(function());
            public Task RestartAsync() => Task.CompletedTask;
            public void Send(string name, object payload) => Sent.Add((name, payload));
        }
    }
}

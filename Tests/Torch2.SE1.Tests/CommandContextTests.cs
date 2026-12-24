using Torch2.API.Attributes;
using Torch2.API.Models.Commands;
using Torch2.SE1.Commands;
using Torch2.SE1.Commands.Configs;
using Torch2.Utils.Services;
using Torch2.Utils.Services.Commands.Contexts;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Torch2.SE1.Tests
{
    /// <summary>What the console and the website may run, and what a command receives from the console.</summary>
    public class CommandContextTests
    {
        [CommandGroup("sample", "Sample commands", CommandTypeEnum.Console)]
        public class SampleCommands
        {
            private readonly ICommandContext _ctx;

            public SampleCommands(ICommandContext ctx)
            {
                _ctx = ctx;
            }

            [Command("show", "Shows what it was given")]
            public async Task Show(
                [Input("name")] string name,
                [Input("count")] int count = 7,
                [Option("template")] string template = "none",
                [Option("port")] ushort? port = null,
                [Option("--kill")] bool kill = false)
            {
                await Task.Delay(50);
                _ctx.RespondLine($"{name}|{count}|{template}|{port}|{kill} by {_ctx.Caller}");
            }

            [Command("throw", "Fails at once")]
            public void Throw() => throw new InvalidOperationException("Broken on purpose");

            [Command("throwlater", "Fails after waiting")]
            public async Task ThrowLater()
            {
                await Task.Delay(50);
                throw new InvalidOperationException("Broken a bit later");
            }
        }

        [CommandGroup("mixed", "The commands say themselves where they work")]
        public class MixedCommands
        {
            [Command("console", "Only here", CommandTypeEnum.Console)]
            public void OnlyConsole() { }

            [Command("anywhere", "Says nothing about it")]
            public void Anywhere() { }
        }

        [Fact]
        public void Group_WithoutAType_LeavesItToItsCommands()
        {
            var (commands, _) = Build(typeof(MixedCommands));
            Assert.True(commands.TryGetCommand("mixed.console", out var console));
            Assert.Equal(CommandTypeEnum.Console, console.CommandType);
            Assert.True(commands.TryGetCommand("mixed.anywhere", out var anywhere));
            Assert.Equal(CommandTypeEnum.AdminOnly, anywhere.CommandType);
        }

        private static (CommandService, IServiceProvider) Build(params Type[] types)
        {
            var services = new ServiceCollection();
            services.AddScoped<CommandContextAccessor>();
            services.AddScoped<ICommandContext>(sp => sp.GetRequiredService<CommandContextAccessor>().context);
            var provider = services.BuildServiceProvider();
            var commands = new CommandService(provider);
            foreach (var type in types)
                commands.BuildCommandsFromType(type);
            commands.BuildCLICommands();
            return (commands, provider);
        }

        /// <summary>Verifies that arguments and options reach the command, and that the answer waits for async commands.</summary>
        [Theory]
        [InlineData("World|7|none||False by The console", "World")]
        [InlineData("My World|3|Star System|27016|True by The console", "My World", "3", "--template", "Star System", "--port", "27016", "--kill")]
        public async Task Console_PassesArguments(string expected, params string[] args)
        {
            var (commands, _) = Build(typeof(SampleCommands));
            var line = new string[args.Length + 2];
            line[0] = "sample";
            line[1] = "show";
            args.CopyTo(line, 2);

            Assert.Equal(expected, (await commands.InvokeCLICommand(line)).Trim());
        }

        [Theory]
        [InlineData("sample show \"My World\" 3", "My World|3|none||False by Garrison")]
        [InlineData("help sample", "Shows what it was given")]
        [InlineData("sample nothing", "nothing")]
        public async Task TypedLine_IsRunForTheUserWhoTypedIt(string line, string expected)
        {
            var (commands, _) = Build(typeof(SampleCommands));
            Assert.Contains(expected, await commands.RunLineAsync(line, "Garrison"));
        }

        [Fact]
        public async Task Console_SaysWhenTheServerIsStillLoading()
        {
            Assert.Contains("still loading", await new CommandService(null!).InvokeCLICommand(new[] { "sample", "show" }));
        }

        [Fact]
        public async Task Console_SaysWhichArgumentIsMissing()
        {
            var (commands, _) = Build(typeof(SampleCommands));
            Assert.Contains("Required argument 'name' missing", await commands.InvokeCLICommand(new[] { "sample", "show" }));
        }

        [Theory]
        [InlineData("throw", "Broken on purpose")]
        [InlineData("throwlater", "Broken a bit later")]
        public async Task Console_ShowsErrors(string command, string message)
        {
            var (commands, _) = Build(typeof(SampleCommands));
            Assert.Equal($"The command failed: {message}", (await commands.InvokeCLICommand(new[] { "sample", command })).Trim());
        }

        [Fact]
        public async Task Website_CannotRunConsoleOnlyCommands()
        {
            var (commands, provider) = Build(typeof(SampleCommands));
            Assert.True(commands.TryGetCommand("sample.throw", out var command));

            var context = new WebPanelContext(command, JsonSerializer.SerializeToElement(new { }), "Garrison");
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.RunAsync(provider));
            Assert.Contains("can't be run from here", error.Message);
        }

        /// <summary>Verifies that every command behind the website's Worlds and Players pages passes the check.</summary>
        [Theory]
        [InlineData("config.worlds", "list", "custom", "create", "delete")]
        [InlineData("players", "rank", "kick", "ban", "unban")]
        public void Website_MayRunItsOwnCommands(string group, params string[] names)
        {
            var (commands, _) = Build(typeof(WorldCommands), typeof(PlayerCommands));
            foreach (var name in names)
            {
                Assert.True(commands.TryGetCommand($"{group}.{name}", out var command), name);
                Assert.True(command.CommandType?.HasFlag(CommandTypeEnum.WebPanel), name);
            }
        }
    }
}

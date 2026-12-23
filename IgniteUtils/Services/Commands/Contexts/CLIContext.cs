#nullable enable
using IgniteAPI.Models.Commands;
using InstanceUtils.Services.Commands.Contexts;
using System;
using System.CommandLine;
using System.Linq;

namespace InstanceUtils.Services.Commands
{
    /// <summary>A command that somebody typed.</summary>
    public class CLIContext : CommandContext
    {
        private readonly Command _command;
        private readonly ParseResult _parsed;

        public CLIContext(Command command, CommandDescriptor descriptor, ParseResult parsed)
            : base(descriptor, (parsed.InvocationConfiguration as CallerConfiguration)?.Caller ?? "The console")
        {
            _command = command;
            _parsed = parsed;
        }

        public override CommandTypeEnum CommandTypeContext => CommandTypeEnum.Console;
        public override void Respond(string response) => _parsed.InvocationConfiguration.Output.Write(response);
        public override void RespondLine(string response) => _parsed.InvocationConfiguration.Output.WriteLine(response);

        protected override bool TryGetInput(CommandInputDescriptor input, out object? value)
        {
            var given = _parsed.GetResult(_command.Arguments.First(a => a.Name == input.Name))?.Tokens.Count > 0;
            value = given ? GetValue(input.Name, input.InputType) : null;
            return given;
        }

        protected override bool TryGetOption(CommandOptionDescriptor option, out object? value)
        {
            var given = _parsed.GetResult(_command.Options.First(o => o.Name == option.CliName))?.Implicit == false;
            value = given ? GetValue(option.CliName, option.OptionType) : null;
            return given;
        }

        // The parser only converts to the type that the argument was declared with.
        private object? GetValue(string name, Type type) =>
            typeof(ParseResult).GetMethod(nameof(ParseResult.GetValue), new[] { typeof(string) })!
                .MakeGenericMethod(type)
                .Invoke(_parsed, new object[] { name });
    }

    /// <summary>Tells a typed command who typed it.</summary>
    public class CallerConfiguration : InvocationConfiguration
    {
        public string Caller { get; set; } = "The console";
    }
}

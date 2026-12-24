#nullable enable
using Torch2.API.Machines;
using Torch2.API.Models.Commands;
using System;
using System.Text;
using System.Text.Json;

namespace Torch2.Utils.Services.Commands.Contexts
{
    /// <summary>A command behind one of the website's own buttons.</summary>
    public class WebPanelContext : CommandContext
    {
        private readonly JsonElement _args;
        private readonly StringBuilder _response = new StringBuilder();

        public WebPanelContext(CommandDescriptor command, JsonElement args, string caller) : base(command, caller) => _args = args;

        /// <summary>Everything the command said, for the user.</summary>
        public string Response => _response.ToString().Trim();

        public override CommandTypeEnum CommandTypeContext => CommandTypeEnum.WebPanel;
        public override void Respond(string response) => _response.Append(response);
        public override void RespondLine(string response) => _response.AppendLine(response);

        protected override bool TryGetInput(CommandInputDescriptor input, out object? value) => TryGet(input.Name, input.InputType, out value);
        protected override bool TryGetOption(CommandOptionDescriptor option, out object? value) => TryGet(option.Name, option.OptionType, out value);

        private bool TryGet(string name, Type type, out object? value)
        {
            var given = _args.ValueKind == JsonValueKind.Object && _args.TryGetProperty(name.TrimStart('-'), out _);
            value = given ? _args.GetProperty(name.TrimStart('-')).Deserialize(type, MachineProtocol.JsonOptions) : null;
            return given;
        }
    }
}

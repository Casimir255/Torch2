#nullable enable
using IgniteAPI.Models.Commands;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace InstanceUtils.Services.Commands.Contexts
{
    /// <summary>Runs a command. Where it came from only decides how its arguments are read and where the answer goes.</summary>
    public abstract class CommandContext : ICommandContext
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        protected CommandContext(CommandDescriptor command, string caller)
        {
            Command = command;
            Caller = caller;
        }

        public abstract CommandTypeEnum CommandTypeContext { get; }
        public string Caller { get; }
        public CommandDescriptor Command { get; }
        public string CommandName => Command.Name;
        public bool Failed { get; private set; }

        public abstract void Respond(string response);
        public abstract void RespondLine(string response);

        public void Fail(string reason)
        {
            Failed = true;
            RespondLine(reason);
        }

        /// <summary>Runs the command and waits until it has finished. What the command throws comes out of here.</summary>
        public async Task RunAsync(IServiceProvider services)
        {
            if (Command.CommandType?.HasFlag(CommandTypeContext) != true)
                throw new InvalidOperationException($"The command '{Command.Path}' can't be run from here.");

            // Without the arguments, because they can have passwords in them.
            Logger.Info($"{Caller} runs '{Command.Path}'");

            using (var scope = services.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<CommandContextAccessor>().context = this;
                var target = ServiceExtensions.CreateInstance(Command.DeclaringType, scope.ServiceProvider);
                try
                {
                    if (Command.Method.Invoke(target, Command.Method.GetParameters().Select(GetArgument).ToArray()) is Task task)
                        await task;
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    // Reflection wraps what the command threw.
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                }
            }
        }

        private object? GetArgument(ParameterInfo parameter)
        {
            var input = Command.Inputs.FirstOrDefault(i => i.ArgName == parameter.Name);
            var option = Command.Options.FirstOrDefault(o => o.ArgName == parameter.Name);
            if (input != null ? TryGetInput(input, out var value) : option != null && TryGetOption(option, out value))
                return value;

            if (parameter.HasDefaultValue)
                return parameter.DefaultValue;
            if (input?.IsRequired == true)
                throw new InvalidOperationException($"'{input.Name}' is missing.");
            return parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
        }

        /// <returns>False when it wasn't given.</returns>
        protected abstract bool TryGetInput(CommandInputDescriptor input, out object? value);

        /// <returns>False when it wasn't given.</returns>
        protected abstract bool TryGetOption(CommandOptionDescriptor option, out object? value);
    }
}

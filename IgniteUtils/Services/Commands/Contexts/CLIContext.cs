using InstanceUtils.Services.Commands;
using InstanceUtils.Services.Commands.Contexts;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using IgniteAPI.Models.Commands;

namespace InstanceUtils.Services.Commands
{
    public class CLIContext : ICommandContext
    {
        public CommandTypeEnum CommandTypeContext => CommandTypeEnum.Console;
        private Logger _logger = LogManager.GetCurrentClassLogger();

        public Command CLICommand { get; private set; }

        public CommandDescriptor Command { get; private set; }

        public ParseResult ParseResult { get; private set; }

        public string CommandName { get; private set; }



        public CLIContext(Command command, CommandDescriptor cmdDescriptor, ParseResult parseResult)
        {
            CLICommand = command;
            Command = cmdDescriptor;
            ParseResult = parseResult;
            CommandName = command.Name;
        }


        public void Respond(string response)
        {
            ParseResult.InvocationConfiguration.Output.Write(response);
        }

        public void RespondLine(string response)
        {
            ParseResult.InvocationConfiguration.Output.WriteLine(response);
        }

        public bool Failed { get; private set; }

        public void Fail(string reason)
        {
            Failed = true;
            RespondLine(reason);
        }

        /// <summary>Runs the command and waits until it has finished. Errors are shown to whoever typed it.</summary>
        public async Task RunCommandAsync(IServiceProvider serviceProvider)
        {
            try
            {
                //Create scope for DI
                using (var scope = serviceProvider.CreateScope())
                {
                    //Set the context accessor
                    var accessor = scope.ServiceProvider.GetRequiredService<CommandContextAccessor>();
                    accessor.context = this;

                    //Get instance of the declaring type
                    var declaringInstance = ServiceExtensions.CreateInstance(Command.DeclaringType, scope.ServiceProvider);

                    var args = Command.Method.GetParameters().Select(GetArgument).ToArray();
                    if (Command.Method.Invoke(declaringInstance, args) is Task task)
                        await task;
                }
            }
            catch (Exception ex)
            {
                // Reflection wraps what the command threw.
                var error = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                _logger.Error(error, $"The command '{CommandName}' failed");
                Fail($"The command failed: {error.Message}");
            }
        }

        private object? GetArgument(ParameterInfo parameter)
        {
            var input = Command.Inputs.FirstOrDefault(i => i.ArgName == parameter.Name);
            if (input != null)
            {
                var result = ParseResult.GetResult(CLICommand.Arguments.First(a => a.Name == input.Name));
                return result?.Tokens.Count > 0 ? GetValue(input.Name, input.InputType) : GetDefault(parameter);
            }

            var option = Command.Options.FirstOrDefault(o => o.ArgName == parameter.Name);
            if (option != null)
            {
                var result = ParseResult.GetResult(CLICommand.Options.First(o => o.Name == option.CliName));
                return result?.Implicit == false ? GetValue(option.CliName, option.OptionType) : GetDefault(parameter);
            }

            return GetDefault(parameter);
        }

        // The parser only converts to the type that the argument was declared with.
        private object? GetValue(string name, Type type) =>
            typeof(ParseResult).GetMethod(nameof(System.CommandLine.ParseResult.GetValue), new[] { typeof(string) })
                .MakeGenericMethod(type)
                .Invoke(ParseResult, new object[] { name });

        private static object? GetDefault(ParameterInfo parameter)
        {
            if (parameter.HasDefaultValue)
                return parameter.DefaultValue;

            return parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
        }
    }
}

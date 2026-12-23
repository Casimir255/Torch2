using System.Text.Json;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Machines;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>
    /// Sends commands from the web UI to the machine that runs an instance, and shows the user what came of it.
    /// </summary>
    public class InstanceCommandService(MachineRegistry machines, ISnackbar snackbar, AuthenticationStateProvider login)
    {
        private static readonly Dictionary<string, string> Lifecycle = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Server/Start"] = MachineOperations.StartServer,
            ["Server/Open"] = MachineOperations.OpenServer,
            ["Server/Stop"] = MachineOperations.StopServer,
            ["Server/Restart"] = MachineOperations.RestartServer,
            ["Server/Kill"] = MachineOperations.KillServer
        };

        public Task<bool> SendCommand(TorchInstanceBase? instance, string command) => SendCommand(instance, command, new { });

        /// <summary>
        /// Runs "Server/Start" and the like, or an action of one of the game's features, such as
        /// "Config/Worlds/Create" for the action "create" of the feature "worlds".
        /// </summary>
        /// <returns>True when it worked. Otherwise the user has been told why.</returns>
        public async Task<bool> SendCommand(TorchInstanceBase? instance, string command, object args)
        {
            if (Lifecycle.TryGetValue(command, out var operation))
                return (await RunAsync(instance, operation)).Success;

            if (command.Split('/') is not ["Config", var feature, var action])
            {
                snackbar.Add("Servers can't do that yet.", Severity.Warning);
                return false;
            }

            var result = await RunAsync(instance, MachineOperations.InvokeFeature, new FeatureRequest
            {
                Feature = feature.ToLowerInvariant(),
                Action = action.ToLowerInvariant(),
                Args = JsonSerializer.SerializeToElement(args)
            });
            return result.Success;
        }

        /// <summary>Runs any operation on the instance and shows the reason when it fails.</summary>
        public async Task<OperationResult> RunAsync(TorchInstanceBase? instance, string operation, object? payload = null)
        {
            if (payload is FeatureRequest or FileChangeRequest or UndoFileRequest)
            {
                var user = (await login.GetAuthenticationStateAsync()).User.Identity?.Name;
                if (payload is FeatureRequest feature)
                    feature.User = user;
                else if (payload is FileChangeRequest change)
                    change.User = user;
                else if (payload is UndoFileRequest undo)
                    undo.User = user;
            }

            var result = instance == null
                ? OperationResult.Fail("That instance no longer exists.")
                : await machines.ExecuteAsync(instance.MachineId, operation, instance.InstanceID, payload);
            if (!result.Success)
                snackbar.Add(result.Message ?? "That didn't work.", Severity.Error);
            return result;
        }
    }
}

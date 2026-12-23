using System.Text.Json;
using IgniteAPI.Games;
using IgniteManager.Configs;

namespace IgniteManager.Games.Apps;

/// <summary>
/// Runs a program from the manager's settings file. The website can start and stop it, but the program and its
/// arguments can only be changed on the machine itself.
/// </summary>
public class AppGameModule : IGameModule
{
    private const string Port = "port";

    private readonly AppDefinition _app;

    public GameDescriptor Descriptor { get; }
    public IReadOnlyList<IGameFeature> Features { get; } = [new ConsoleFeature()];

    public AppGameModule(AppDefinition app)
    {
        _app = app;
        var executable = Executable;
        var available = File.Exists(executable);
        Descriptor = new GameDescriptor
        {
            Id = $"app:{app.Id}",
            Name = app.Name.Length > 0 ? app.Name : app.Id,
            Description = "Added in this machine's settings file",
            IsAvailable = available,
            UnavailableReason = available ? null : $"{executable} wasn't found.",
            Features = Features.Select(f => f.Descriptor).ToList()
        };

        if (app.Arguments.Any(a => a.Contains("{port}")))
            Descriptor.Settings.Add(new SettingField { Key = Port, Label = "Port", Type = SettingType.Port, Required = true });
    }

    private string Executable => ManagerConfig.Resolve(_app.Executable);

    public Task InstallAsync(ServerContext server, bool update, IProgress<string> progress, CancellationToken ct) =>
        File.Exists(Executable) ? Task.CompletedTask : throw new GameOperationException($"{Executable} wasn't found.");

    public LaunchSpec CreateLaunch(ServerContext server, LaunchMode mode) => new()
    {
        FileName = Executable,
        WorkingDirectory = _app.WorkingDirectory.Length > 0 ? ManagerConfig.Resolve(_app.WorkingDirectory) : server.DataDirectory,
        Arguments = _app.Arguments.Select(argument => argument
            .Replace("{port}", server.Settings.GetInt(Port)?.ToString() ?? "")
            .Replace("{data}", server.DataDirectory)
            .Replace("{name}", server.Name)).ToList()
    };

    public async Task<bool> RequestStopAsync(ServerContext server, CancellationToken ct)
    {
        if (_app.StopCommand.Length == 0 || server.WriteInput == null)
            return false;

        await server.WriteInput(_app.StopCommand);
        return true;
    }

    private sealed class ConsoleFeature : IGameFeature
    {
        public FeatureDescriptor Descriptor { get; } = new()
        {
            Id = "console",
            Name = "Console",
            Description = "Send a line to the program's console",
            Actions =
            [
                new()
                {
                    Id = "send", Name = "Send",
                    Inputs = [new() { Key = "text", Label = "Text", Required = true }]
                }
            ]
        };

        public async Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct)
        {
            if (server.WriteInput == null)
                throw new GameOperationException("The program isn't running, or was started before the manager was.");

            var text = args.GetProperty("text").ToString();
            await server.WriteInput(text.ReplaceLineEndings(" "));
            return "Sent.";
        }
    }
}

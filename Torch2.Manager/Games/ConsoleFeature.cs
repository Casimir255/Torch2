using System.Text.Json;
using Torch2.API.Games;

namespace Torch2.Manager.Games;

/// <summary>Lets people type into the server's console. The website shows the box for it below the log.</summary>
/// <param name="run">Runs a line and returns the answer, if there is one.</param>
public class ConsoleFeature(Func<ServerContext, string, CancellationToken, Task<string?>> run) : IGameFeature
{
    public FeatureDescriptor Descriptor { get; } = new()
    {
        Id = WellKnownFeatures.Console,
        Name = "Console",
        Description = "Send a line to the server's console",
        Actions =
        [
            new()
            {
                Id = "send", Name = "Send",
                Inputs = [new() { Key = "text", Label = "Text", Required = true }]
            }
        ]
    };

    public Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct) =>
        run(server, args.GetProperty("text").ToString().ReplaceLineEndings(" "), ct);
}

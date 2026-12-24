using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Links;

namespace Torch2.Manager.Games;

/// <summary>
/// A feature whose actions are commands inside the server's own process. Action "list" of a feature with the path
/// "config.worlds" runs the command "config.worlds.list".
/// </summary>
public class LinkCommandFeature(FeatureDescriptor descriptor, string commandPath) : IGameFeature
{
    public FeatureDescriptor Descriptor => descriptor;

    public async Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct)
    {
        if (server.Link == null)
            throw new GameOperationException("Start the server or open it for setup first.");

        var answer = await server.Link.RequestAsync(
            LinkNames.Command, new LinkCommand { Path = $"{commandPath}.{action}", Args = args, User = server.User }, ct);
        return answer.ValueKind == JsonValueKind.String ? answer.GetString() : null;
    }
}

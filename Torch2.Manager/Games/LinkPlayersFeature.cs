using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Manager.Games;

/// <summary>
/// The players of a game with a link. Its process answers <see cref="MachineOperations.GetPlayers"/>, and each action is
/// one of its commands. "kick" runs "players.kick".
/// </summary>
public sealed class LinkPlayersFeature(params ActionDescriptor[] actions) : LinkCommandFeature(new FeatureDescriptor
{
    Id = WellKnownFeatures.Players,
    Name = "Players",
    Description = "Who plays on this server",
    Actions = [.. actions.Select(WithPlayer)]
}, "players"), IPlayerFeature
{
    public async Task<PlayerList> GetPlayersAsync(ServerContext server, CancellationToken ct)
    {
        if (server.Link == null)
            throw new GameOperationException("The server isn't running.");

        var answer = await server.Link.RequestAsync(MachineOperations.GetPlayers, null, ct);
        return answer.Deserialize<PlayerList>(MachineProtocol.JsonOptions) ?? new PlayerList();
    }

    private static ActionDescriptor WithPlayer(ActionDescriptor action)
    {
        action.Inputs.Insert(0, new() { Key = PlayerInput.Player, Label = "Player", Required = true });
        return action;
    }
}

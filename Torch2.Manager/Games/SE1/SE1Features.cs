using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Links;
using Torch2.API.Models.SE1;

namespace Torch2.Manager.Games.SE1;

/// <summary>What a Space Engineers server can do beyond starting and stopping. Each action is an Torch2.SE1 command.</summary>
internal static class SE1Features
{
    public static List<IGameFeature> Create() =>
    [
        new LinkCommandFeature(new FeatureDescriptor
        {
            Id = WellKnownFeatures.Worlds,
            Name = "Worlds",
            Description = "The worlds on this server",
            Actions =
            [
                new() { Id = "list", Name = "Refresh worlds" },
                new() { Id = "custom", Name = "Refresh world templates" },
                new() { Id = "create", Name = "Create world", Inputs = [Text("worldname", "World name", true), Text("template", "Template")] },
                new() { Id = "delete", Name = "Delete world", IsDestructive = true, Inputs = [Text("worldname", "World name", true)] }
            ]
        }, "config.worlds"),

        new ConsoleFeature(RunAsync),
        new BackupFeature(),
        new LinkPlayersFeature(
            new() { Id = "rank", Name = "Change rank", Inputs = [Rank()] },
            new() { Id = "kick", Name = "Kick", IsDestructive = true, Description = "They are disconnected, and can join again after 5 minutes." },
            new() { Id = "ban", Name = "Ban", IsDestructive = true, Description = "They are disconnected if they are online, and can't join again until you unban them." },
            new() { Id = "unban", Name = "Unban" }),
        new ChatFeature()
    ];

    private static async Task<string?> RunAsync(ServerContext server, string line, CancellationToken ct)
    {
        if (server.Link == null)
            throw new GameOperationException("Start the server or open it for setup first.");

        var answer = await server.Link.RequestAsync(LinkNames.ConsoleLine, new LinkConsoleLine { Text = line, User = server.User }, ct);
        return answer.ValueKind == JsonValueKind.String ? answer.GetString() : null;
    }

    /// <summary>Owner isn't one of them, because the game takes its owners from the administrators in the settings.</summary>
    private static SettingField Rank() => new()
    {
        Key = PlayerInput.Rank, Label = "Rank", Type = SettingType.Choice, Required = true,
        Options = [.. SE1Players.Ranks],
        Description = "Counts at once, and stays with this world. Admins can do almost everything in the game."
    };

    private static SettingField Text(string key, string label, bool required = false) =>
        new() { Key = key, Label = label, Required = required };

    /// <summary>Chat only arrives as events, so there is nothing to run.</summary>
    private sealed class ChatFeature : IGameFeature
    {
        public FeatureDescriptor Descriptor { get; } =
            new() { Id = WellKnownFeatures.Chat, Name = "Chat", Description = "Shows the game's chat" };

        public Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct) =>
            throw new GameOperationException("Chat has no actions.");
    }
}

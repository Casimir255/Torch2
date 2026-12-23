using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Links;

namespace IgniteManager.Games.SE1;

/// <summary>What a Space Engineers server can do beyond starting and stopping. Each action is an IgniteSE1 command.</summary>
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
        new ChatFeature()
    ];

    private static async Task<string?> RunAsync(ServerContext server, string line, CancellationToken ct)
    {
        if (server.Link == null)
            throw new GameOperationException("Start the server or open it for setup first.");

        var answer = await server.Link.RequestAsync(LinkNames.ConsoleLine, new LinkConsoleLine { Text = line, User = server.User }, ct);
        return answer.ValueKind == JsonValueKind.String ? answer.GetString() : null;
    }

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

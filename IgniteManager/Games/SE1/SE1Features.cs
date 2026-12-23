using IgniteAPI.Games;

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
                new() { Id = "delete", Name = "Delete world", IsDestructive = true, Inputs = [Text("worldname", "World name", true)] },
                new() { Id = "setmodlist", Name = "Link a mod list", Inputs = [Text("worldname", "World name", true), Text("modlistname", "Mod list")] }
            ]
        }, "config.worlds"),

        new LinkCommandFeature(new FeatureDescriptor
        {
            Id = WellKnownFeatures.Profiles,
            Name = "Profiles",
            Description = "Named sets of server settings",
            Actions =
            [
                new() { Id = "list", Name = "Refresh profiles" },
                new() { Id = "create", Name = "Create profile", Inputs = [Text("name", "Profile name", true)] },
                new() { Id = "load", Name = "Use profile", Inputs = [Text("name", "Profile name", true)] },
                new() { Id = "update", Name = "Change profile", Inputs = [Text("name", "Profile name", true)] },
                new() { Id = "delete", Name = "Delete profile", IsDestructive = true, Inputs = [Text("name", "Profile name", true)] },
                new() { Id = "dedicatedcfg", Name = "Read or save game settings" }
            ]
        }, "config.profiles"),

        new ChatFeature()
    ];

    private static SettingField Text(string key, string label, bool required = false) =>
        new() { Key = key, Label = label, Required = required };

    /// <summary>Chat only arrives as events, so there is nothing to run.</summary>
    private sealed class ChatFeature : IGameFeature
    {
        public FeatureDescriptor Descriptor { get; } =
            new() { Id = WellKnownFeatures.Chat, Name = "Chat", Description = "Shows the game's chat" };

        public Task<string?> InvokeAsync(ServerContext server, string action, System.Text.Json.JsonElement args, CancellationToken ct) =>
            throw new GameOperationException("Chat has no actions.");
    }
}

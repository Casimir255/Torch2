using System.Text.Json;
using Torch2.API.Games;

namespace Torch2.Manager.Games;

/// <summary>Tells the website that a game's worlds can be backed up. The manager itself does the work.</summary>
internal sealed class BackupFeature : IGameFeature
{
    public FeatureDescriptor Descriptor { get; } =
        new() { Id = WellKnownFeatures.Backups, Name = "Backups", Description = "Copies of this server's worlds that you can go back to" };

    public Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct) =>
        throw new GameOperationException("Use the Backups page.");
}

namespace Torch2.Manager.Steam;

/// <summary>Downloads items from the Steam Workshop.</summary>
public interface IWorkshop
{
    /// <summary>
    /// Downloads the newest version of each item into a Steam library in <paramref name="folder"/>. Items that Steam
    /// refuses are left out without an error, so look at what arrived.
    /// </summary>
    /// <param name="appId">The game the items belong to.</param>
    /// <param name="output">Gets every line Steam prints, as it happens.</param>
    Task DownloadItemsAsync(int appId, IReadOnlyCollection<ulong> items, string folder, Action<string> output, CancellationToken ct);
}

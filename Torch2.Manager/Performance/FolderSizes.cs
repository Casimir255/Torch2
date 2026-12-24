using Torch2.API.Machines;

namespace Torch2.Manager.Performance;

public static class FolderSizes
{
    private static readonly EnumerationOptions Everything = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,

        // A link's files are somewhere else, and counted there.
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private static readonly EnumerationOptions Direct = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>The size of all files in a folder, or 0 when it doesn't exist.</summary>
    public static long Of(string folder, CancellationToken ct) => Sum(folder, Everything, ct);

    /// <summary>The folder's parts with something in them, largest first. Loose files are together one part.</summary>
    /// <param name="detailed">The name of a part to split up again. Its files are still read only once.</param>
    public static List<FolderSize> Parts(string folder, CancellationToken ct, string? detailed = null)
    {
        if (!Directory.Exists(folder))
            return [];

        var parts = Directory.GetDirectories(folder, "*", Direct)
            .Select(f => Path.GetFileName(f) == detailed ? Split(f, ct) : new FolderSize { Name = Path.GetFileName(f), Bytes = Of(f, ct) })
            .Append(new FolderSize { Name = "Other files", Bytes = Sum(folder, Direct, ct) });
        return [.. parts.Where(p => p.Bytes > 0).OrderByDescending(p => p.Bytes)];
    }

    private static FolderSize Split(string folder, CancellationToken ct)
    {
        var parts = Parts(folder, ct);
        return new FolderSize { Name = Path.GetFileName(folder), Bytes = parts.Sum(p => p.Bytes), Parts = parts };
    }

    private static long Sum(string folder, EnumerationOptions options, CancellationToken ct)
    {
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    total += file.Length;
                }
                catch (IOException)
                {
                    // Deleted just now, for example an old save.
                }
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing there yet, or no longer.
        }

        return total;
    }
}

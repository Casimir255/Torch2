namespace Torch2.Manager.Backups;

/// <summary>
/// Puts an unpacked world in place by swapping folders, so a failure halfway leaves the old world. The work happens
/// beside the folder that holds the worlds, because folders can only be moved within one disk.
/// </summary>
public sealed class Staging : IDisposable
{
    private readonly string _root;
    private readonly string _worldFolder;

    public Staging(string worldFolder)
    {
        _root = RootFor(worldFolder);
        _worldFolder = worldFolder;
        Recover(worldFolder);
        Directory.CreateDirectory(Unpacked);
    }

    public string Unpacked => Path.Combine(_root, "new");

    private string Old => Path.Combine(_root, "old");

    /// <param name="companions">The world's other files, by their name in the backup.</param>
    public void Replace(string worldFolder, IReadOnlyDictionary<string, string> companions)
    {
        var world = Path.Combine(Unpacked, BackupArchive.WorldFolder);
        if (!Directory.Exists(world))
            throw new InvalidDataException("The backup holds no world.");

        var old = Path.Combine(Old, Path.GetFileName(worldFolder));
        var before = companions.Values.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
        Directory.CreateDirectory(Old);
        Directory.CreateDirectory(Path.GetDirectoryName(worldFolder)!);
        if (Directory.Exists(worldFolder))
            Move(worldFolder, old);
        try
        {
            foreach (var (name, path) in companions)
            {
                var file = Path.Combine(Unpacked, BackupArchive.CompanionFolder, name);
                Put(path, File.Exists(file) ? File.ReadAllBytes(file) : null);
            }

            Move(world, worldFolder);
        }
        catch
        {
            foreach (var (path, content) in before)
                Put(path, content);
            if (Directory.Exists(old) && !Directory.Exists(worldFolder))
                Move(old, worldFolder);
            throw;
        }
    }

    /// <summary>Puts back a world that was moved aside when the manager ended, and removes what is left over.</summary>
    public static void Recover(string worldFolder)
    {
        var root = RootFor(worldFolder);
        if (!Directory.Exists(root))
            return;

        var old = Path.Combine(root, "old");
        if (Directory.Exists(old))
        {
            foreach (var world in Directory.GetDirectories(old))
            {
                var original = Path.Combine(Path.GetDirectoryName(worldFolder)!, Path.GetFileName(world));
                Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                if (!Directory.Exists(original))
                    Move(world, original);
            }
        }

        Directory.Delete(root, recursive: true);
    }

    public void Dispose()
    {
        try
        {
            Recover(_worldFolder); // Never throws away an old world that has nothing in its place.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next restore, or the manager's next start, removes it.
        }
    }

    private static string RootFor(string worldFolder) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(worldFolder))!)!, ".restore");

    private static void Put(string path, byte[]? content)
    {
        if (content == null)
        {
            if (File.Exists(path)) // Deleting fails when even its folder doesn't exist.
                File.Delete(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    /// <summary>Virus scanners and Explorer can hold on to a folder for a moment.</summary>
    private static void Move(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (attempt < 10 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }
}

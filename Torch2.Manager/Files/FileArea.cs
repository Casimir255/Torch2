using System.Text.RegularExpressions;
using Torch2.API.Games;

namespace Torch2.Manager.Files;

/// <summary>
/// The files of one server that people may see and change. Every path from the website goes through here, so none can
/// lead out of the server's folder or to a hidden file.
/// </summary>
internal sealed partial class FileArea(string root, ServerFileRules rules, bool isServerOn)
{
    /// <summary>The end of the name of a file that is still being written.</summary>
    public const string Unfinished = ".torch2-new";

    // These could run on the machine. Plugins are added on their own page.
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".appx", ".bat", ".cmd", ".com", ".cpl", ".dll", ".exe", ".hta", ".js", ".jse", ".lnk", ".msi", ".msix", ".msp", ".ocx", ".pif",
        ".ps1", ".psd1", ".psm1", ".reg", ".scr", ".sh", ".so", ".sys", ".url", ".vbe", ".vbs", ".wsf", ".wsh"
    };

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public ServerFileRules Rules => rules;
    public bool IsServerOn => isServerOn;

    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$)(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceNames();

    /// <summary>Finds a file or folder that exists.</summary>
    public AreaPath Find(string path)
    {
        var (found, missing) = Walk(path);
        return missing.Count == 0 ? found : throw new GameOperationException($"'{Path.GetFileName(path)}' no longer exists.");
    }

    /// <summary>Finds the place for a file that may not exist yet. Its folder has to.</summary>
    /// <param name="isKnown">For a file that was here before, so its name isn't checked again.</param>
    public AreaPath FindPlace(string path, bool isKnown = false)
    {
        var (found, missing) = Walk(path);
        if (missing.Count > 1 || (missing.Count == 1 && !Directory.Exists(found.Full)))
            throw new GameOperationException("The folder for this file no longer exists.");
        if (missing.Count == 0)
            return found;

        if (!isKnown)
            CheckNewName(missing[0]);
        var place = Child(found, missing[0]);

        // A short name like PLUGIN~1.JSO opens a file that is listed under its long name.
        if (File.Exists(place.Full) || Directory.Exists(place.Full))
            throw new GameOperationException("Use the file's whole name.");
        return IsHidden(place.Relative) ? throw new GameOperationException("Torch2 uses that name itself. Choose another one.") : place;
    }

    public IEnumerable<FileSystemInfo> List(AreaPath folder) =>
        new DirectoryInfo(folder.Full).EnumerateFileSystemInfos().Where(e => e.LinkTarget == null && !IsHidden(Child(folder, e.Name).Relative));

    public AreaPath Child(AreaPath folder, string name) =>
        new(folder.Relative.Length == 0 ? name : $"{folder.Relative}/{name}", Path.Combine(folder.Full, name));

    /// <summary>Why the file can't be changed right now, or null.</summary>
    public string? Locked(string relative) => isServerOn && Matches(rules.InUse, relative) && !Matches(rules.NotInUse, relative)
        ? "The game overwrites the files of this world while the server is on. Stop the server first."
        : null;

    public bool IsFixed(string relative) => relative.Length == 0 || rules.Fixed.Any(p => MatchesExactly(p, relative));

    /// <summary>A program may not be put on the machine this way.</summary>
    public static void CheckNewName(string name)
    {
        if (name.Length is 0 or > 150 || name.Trim() != name || name.EndsWith('.') || name.EndsWith(Unfinished, StringComparison.OrdinalIgnoreCase)
            || name.Any(c => c < ' ' || "\\/:*?\"<>|".Contains(c)) || DeviceNames().IsMatch(name))
            throw new GameOperationException("That isn't a name a file can have.");
        if (Programs.Contains(Path.GetExtension(name)))
            throw new GameOperationException("Programs and scripts can't be added here. Use the Plugins page for plugins.");
    }

    /// <summary>Checks that a file or folder, with everything in it, may be renamed or deleted.</summary>
    public void CheckMovable(AreaPath path)
    {
        if (IsFixed(path.Relative))
            throw new GameOperationException("Torch2 or the game needs this folder, so it can't be renamed or deleted.");
        if (Locked(path.Relative) is { } locked)
            throw new GameOperationException(locked);
        if (!Directory.Exists(path.Full))
            return;

        foreach (var entry in new DirectoryInfo(path.Full).EnumerateFileSystemInfos())
        {
            var child = Child(path, entry.Name);
            if (entry.LinkTarget != null || IsHidden(child.Relative) || IsFixed(child.Relative))
                throw new GameOperationException("Something in this folder is needed by Torch2 or the game, so it can't be renamed or deleted.");
            if (entry is DirectoryInfo || Locked(child.Relative) != null)
                CheckMovable(child);
        }
    }

    public bool IsHidden(string relative)
    {
        var name = relative[(relative.LastIndexOf('/') + 1)..];
        return name.EndsWith(Unfinished, StringComparison.OrdinalIgnoreCase) || Matches(rules.Hidden, relative)
            || (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && Matches(rules.Hidden, relative[..^4]));
    }

    /// <summary>
    /// Follows the path name by name and only takes names that the folders really list. That rules out "..", other
    /// spellings of a hidden name, and links to somewhere else.
    /// </summary>
    private (AreaPath Found, List<string> Missing) Walk(string path)
    {
        var current = new AreaPath("", _root);
        var names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < names.Length; i++)
        {
            var folder = new DirectoryInfo(current.Full);
            var entries = folder.Exists ? folder.EnumerateFileSystemInfos().Where(e => e.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase)).ToList() : [];
            var entry = entries.FirstOrDefault(e => e.Name == names[i]) ?? (OperatingSystem.IsWindows() ? entries.FirstOrDefault() : null);
            if (entry == null)
                return (current, [.. names[i..]]);

            current = Child(current, entry.Name);
            if (entry.LinkTarget != null || IsHidden(current.Relative))
                throw new GameOperationException("That file isn't available here.");
        }

        return (current, []);
    }

    /// <summary>True for the pattern's own path and everything inside it.</summary>
    private static bool Matches(IEnumerable<string> patterns, string relative)
    {
        var names = relative.Split('/');
        return patterns.Any(pattern => pattern.Split('/') is var wanted && wanted.Length <= names.Length && SameNames(wanted, names));
    }

    private static bool MatchesExactly(string pattern, string relative)
    {
        var (wanted, names) = (pattern.Split('/'), relative.Split('/'));
        return wanted.Length == names.Length && SameNames(wanted, names);
    }

    private static bool SameNames(string[] wanted, string[] names) =>
        wanted.Zip(names).All(n => n.First == "*" || n.First.Equals(n.Second, StringComparison.OrdinalIgnoreCase));
}

/// <param name="Relative">With slashes, from the server's data folder. Empty for that folder itself.</param>
internal readonly record struct AreaPath(string Relative, string Full)
{
    public string Name => Path.GetFileName(Full);
}

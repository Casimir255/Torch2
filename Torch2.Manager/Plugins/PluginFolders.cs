using System.IO.Compression;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Plugins;

namespace Torch2.Manager.Plugins;

/// <summary>
/// Plugins that a server loads from a folder on this machine, such as a build output, instead of a package. Each start
/// copies the folder into the server's data, so the plugin can be built again while the server runs.
/// </summary>
internal static class PluginFolders
{
    private const string Copies = "PluginFiles";

    /// <summary>Reads the plugin in the folder. The server's part is in the folder server, or next to plugin.json.</summary>
    public static (PluginManifest Manifest, string ServerFolder) Read(string folder)
    {
        // Another computer's share would get this machine's sign-in.
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || folder.StartsWith("//"))
            throw new GameOperationException(@"Give the whole path of a folder on the server's machine, such as C:\Plugins\Votes.");
        if (!Directory.Exists(folder))
            throw new GameOperationException($"There is no folder {folder} on the server's machine, or the manager may not open it.");

        try
        {
            if (!File.Exists(Path.Combine(folder, PluginPackage.ManifestFile)))
            {
                var files = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).ToList();
                var other = PluginPackage.ReadOtherFormat(files, name => File.OpenRead(Path.Combine(folder, name)))
                    ?? throw new GameOperationException($"{folder} has no {PluginPackage.ManifestFile}. Choose the folder that has it together with the plugin's DLL.");
                return (other, folder);
            }

            var manifest = PluginPackage.ReadUnpacked(folder);
            manifest.Format = "";
            PluginPackage.Check(manifest);
            if (manifest.Server.Length == 0)
                throw new GameOperationException($"{manifest.Name} only has a part for the website.");

            var server = Path.Combine(folder, PluginPackage.ServerFolder);
            if (!File.Exists(Path.Combine(server, manifest.Server)))
                server = folder;
            if (!File.Exists(Path.Combine(server, manifest.Server)))
                throw new GameOperationException($"{folder} has no {manifest.Server}, which its {PluginPackage.ManifestFile} names. Build the plugin first, or choose its build output.");
            return (manifest, server);
        }
        catch (JsonException ex)
        {
            throw new GameOperationException($"The {PluginPackage.ManifestFile} in {folder} can't be read: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GameOperationException($"The folder {folder} can't be read: {ex.Message}");
        }
    }

    /// <summary>Copies the plugin in the folder for a server that is about to start. The copy looks like an unpacked package.</summary>
    public static (PluginManifest Manifest, string Copy) Copy(string folder, string dataDirectory)
    {
        var (manifest, server) = Read(folder);
        try
        {
            var files = new DirectoryInfo(server).GetFiles("*", SearchOption.AllDirectories);
            if (files.Sum(f => f.Length) > PluginPackage.MaxUnpackedBytes)
                throw new GameOperationException($"The folder {folder} is too large for a plugin.");

            var copy = Path.Combine(dataDirectory, Copies, manifest.Id);
            if (Directory.Exists(copy))
                Directory.Delete(copy, recursive: true);
            if (manifest.Format.Length > 0)
            {
                PluginPackage.WriteOtherFormat(manifest, copy);
                ZipFile.CreateFromDirectory(folder, Path.Combine(copy, PluginPackage.ServerFolder, PluginPackage.OriginalFile));
                return (manifest, copy);
            }

            foreach (var file in files)
            {
                var target = Path.Combine(copy, PluginPackage.ServerFolder, Path.GetRelativePath(server, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                file.CopyTo(target);
            }

            File.Copy(Path.Combine(folder, PluginPackage.ManifestFile), Path.Combine(copy, PluginPackage.ManifestFile));
            return (manifest, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GameOperationException($"The folder {folder} couldn't be copied: {ex.Message}");
        }
    }

    /// <summary>Deletes the copies of plugins that the server doesn't load from a folder any more.</summary>
    public static void CleanUp(string dataDirectory, IEnumerable<PluginChoice> plugins)
    {
        var copies = Path.Combine(dataDirectory, Copies);
        if (!Directory.Exists(copies))
            return;

        var used = plugins.Where(p => p.Folder.Length > 0).Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var copy in Directory.GetDirectories(copies).Where(c => !used.Contains(Path.GetFileName(c))))
        {
            try
            {
                Directory.Delete(copy, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only costs disk space, and it is tried again at the next start.
            }
        }
    }
}

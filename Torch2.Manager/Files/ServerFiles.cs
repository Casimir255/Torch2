using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Torch2.API.Utils;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Files;

/// <summary>
/// Shows and changes the files of a server for the website. Whatever is changed is kept first, so it can be undone.
/// </summary>
public sealed class ServerFiles(FileHistory history, ServerStore store, ILogger<ServerFiles> logger)
{
    private const long MaxBackedUpFile = 10L << 20;

    /// <summary>One change at a time on each server.</summary>
    private readonly ConcurrentDictionary<string, Locker> _locks = new();

    private sealed class Locker
    {
        public bool IsCleanedUp;
    }

    #region Looking

    public FolderListing List(ManagedServer server, string path) => Work(server, area =>
    {
        // A new server gets its folder when it starts for the first time.
        if (path.Length == 0)
            Directory.CreateDirectory(store.DataDirectory(server.Definition.Id));

        var folder = area.Find(path);
        if (!Directory.Exists(folder.Full))
            throw new GameOperationException("That is a file and not a folder.");

        var waiting = Waiting(server);
        var entries = area.List(folder).Select(entry => new FileEntry
        {
            Name = entry.Name,
            IsFolder = entry is DirectoryInfo,
            Size = entry is FileInfo { Exists: true } file ? file.Length : 0,
            ModifiedUtc = entry.LastWriteTimeUtc
        }).ToList();

        // New files that wait aren't in the folder yet.
        foreach (var file in waiting.Where(w => Same(area.Child(folder, Path.GetFileName(w.Path)).Relative, w.Path)))
        {
            if (!entries.Any(e => Same(e.Name, Path.GetFileName(file.Path))) && new FileInfo(history.Kept(server.Definition.Id, file.Id)) is { Exists: true } kept)
                entries.Add(new FileEntry { Name = Path.GetFileName(file.Path), Size = kept.Length, ModifiedUtc = kept.LastWriteTimeUtc, IsFixed = true });
        }

        foreach (var entry in entries)
        {
            var relative = area.Child(folder, entry.Name).Relative;
            entry.Label = area.Rules.Labels.GetValueOrDefault(relative);
            entry.Locked = area.Locked(relative);
            entry.IsFixed |= area.IsFixed(relative);
            entry.IsWaiting = waiting.Any(w => Same(w.Path, relative));
        }

        return new FolderListing
        {
            Path = folder.Relative,
            IsServerOn = area.IsServerOn,
            Locked = area.Locked(folder.Relative),
            Shortcuts = [.. area.Rules.Shortcuts.Where(s => Directory.Exists(Path.Combine(store.DataDirectory(server.Definition.Id), s.Path)))],
            Entries = [.. entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)]
        };
    });

    public FileText Open(ManagedServer server, string path) => Work(server, area =>
    {
        var file = FindFile(server, area, path);
        var shown = Shown(server, file);
        var result = new FileText
        {
            Path = file.Relative,
            Label = LabelOf(area, file.Relative),
            Locked = area.Locked(file.Relative),
            IsWaiting = shown != file.Full,
            IsServerOn = area.IsServerOn
        };

        if (new FileInfo(shown).Length > FileText.MaxBytes)
        {
            result.Problem = "This file is too big to edit here. You can download it, change it and upload it again.";
            return result;
        }

        var data = ReadAll(shown);
        result.Stamp = Stamp(data);
        if (TextFormat.Decode(data) is { } text)
            result.Text = text.Text;
        else
            result.Problem = "This isn't a text file, so it can't be edited here. You can download it.";
        return result;
    });

    public FilePart Read(ManagedServer server, string path, long offset) => Work(server, area =>
    {
        var file = FindFile(server, area, path);
        return FilePart.Read(new FileInfo(Shown(server, file)), offset) ?? throw new GameOperationException("That file no longer exists.");
    });

    /// <summary>Newest first.</summary>
    public List<FileChange> GetChanges(ManagedServer server) => Work(server, _ => history.Load(server.Definition.Id).Changes);

    #endregion

    #region Changing

    public SaveFileResult Save(ManagedServer server, SaveFileRequest request) => Work(server, area =>
    {
        var file = FindFile(server, area, request.Path);
        FileArea.CheckNewName(file.Name);
        CheckNotLocked(area, file);
        var current = ReadAll(Shown(server, file));
        if (request.Stamp != null && request.Stamp != Stamp(current))
            return new SaveFileResult { IsConflict = true };

        var data = (TextFormat.Decode(current) ?? TextFormat.Standard).Encode(request.Text);
        if (data.Length > FileText.MaxBytes)
            throw new GameOperationException("The text is too long to save here. Upload the file instead.");

        var id = history.NewId(server.Definition.Id);
        File.WriteAllBytes(history.Kept(server.Definition.Id, id), data);
        Place(server, area, file, id, request);
        return new SaveFileResult { Stamp = Stamp(data), IsWaiting = request.AtNextStart && area.IsServerOn };
    });

    /// <summary>Takes a piece of a file and returns the id to send the next one with.</summary>
    public string Upload(ManagedServer server, UploadPart part) => Work(server, area =>
    {
        var serverId = server.Definition.Id;
        if (part.UploadId.Length == 0)
        {
            var target = area.FindPlace(part.Path);
            if (Directory.Exists(target.Full))
                throw new GameOperationException($"There is a folder called '{target.Name}' already.");
            FileArea.CheckNewName(target.Name);
            CheckNotLocked(area, target);
            part.UploadId = history.NewId(serverId);
            File.WriteAllBytes(history.Kept(serverId, part.UploadId), part.Data);
            return part.UploadId;
        }

        var file = new FileInfo(FindUpload(serverId, part.UploadId));
        if (file.Length + part.Data.Length > PlaceFileRequest.MaxBytes)
        {
            history.Remove(serverId, part.UploadId);
            throw new GameOperationException("The file is too big. It can be up to 500 MB.");
        }

        using var stream = file.Open(FileMode.Append, FileAccess.Write);
        stream.Write(part.Data);
        return part.UploadId;
    });

    /// <summary>Puts an uploaded file in its place.</summary>
    public void PlaceUpload(ManagedServer server, PlaceFileRequest request) => Work(server, area =>
    {
        var serverId = server.Definition.Id;
        var upload = FindUpload(serverId, request.UploadId);
        try
        {
            var target = area.FindPlace(request.Path);
            FileArea.CheckNewName(target.Name);
            CheckNotLocked(area, target);
            if (new FileInfo(upload).Length != request.Size)
                throw new GameOperationException("The file didn't arrive in one piece. Try again.");
            if (Directory.Exists(target.Full))
                throw new GameOperationException($"There is a folder called '{target.Name}' already.");
            if (File.Exists(target.Full) && !request.Replace)
                throw new GameOperationException($"There is a file called '{target.Name}' already.");
            Place(server, area, target, request.UploadId, request);
        }
        catch
        {
            history.Remove(serverId, request.UploadId);
            throw;
        }

        return true;
    });

    public void Rename(ManagedServer server, RenameFileRequest request) => Work(server, area =>
    {
        var path = area.Find(request.Path);
        area.CheckMovable(path);
        CheckNothingWaits(server, path);
        FileArea.CheckNewName(request.NewName);
        if (path.Name == request.NewName)
            return true;

        var parent = path.Relative.Contains('/') ? path.Relative[..(path.Relative.LastIndexOf('/') + 1)] : "";
        var onlyCase = OperatingSystem.IsWindows() && Same(path.Name, request.NewName);
        var target = onlyCase
            ? new AreaPath(parent + request.NewName, Path.Combine(Path.GetDirectoryName(path.Full)!, request.NewName))
            : area.FindPlace(parent + request.NewName);
        if (!onlyCase && (File.Exists(target.Full) || Directory.Exists(target.Full)))
            throw new GameOperationException($"'{request.NewName}' exists already.");

        var isFolder = Directory.Exists(path.Full);
        Move(path.Full, target.Full);
        history.Add(server.Definition.Id, new FileChange
        {
            Id = history.NewId(server.Definition.Id),
            Path = target.Relative,
            Kind = FileChangeKind.Renamed,
            OldName = path.Name,
            IsFolder = isFolder,
            AtUtc = DateTime.UtcNow,
            User = request.User
        });
        return true;
    });

    public void Delete(ManagedServer server, FileChangeRequest request) => Work(server, area =>
    {
        var path = area.Find(request.Path);
        area.CheckMovable(path);
        CheckNothingWaits(server, path);
        KeepByMoving(server, path, request.User);
        return true;
    });

    /// <summary>Forgets the version that waits for the next start. The file itself stays as it is.</summary>
    public void Cancel(ManagedServer server, string path) => Work(server, _ =>
    {
        DropWaiting(server.Definition.Id, w => Same(w.Path, path));
        return true;
    });

    /// <summary>Takes back one change. What the file is now is kept too, so that can be undone as well.</summary>
    public void Undo(ManagedServer server, UndoFileRequest request) => Work(server, area =>
    {
        var serverId = server.Definition.Id;
        var change = history.Load(serverId).Changes.FirstOrDefault(c => c.Id == request.Id)
            ?? throw new GameOperationException("That change can't be undone any more.");
        var target = area.FindPlace(change.Path, isKnown: true);
        CheckNothingWaits(server, target);
        CheckNotLocked(area, target);
        var exists = File.Exists(target.Full) || Directory.Exists(target.Full);

        switch (change.Kind)
        {
            case FileChangeKind.Renamed:
                if (!exists)
                    throw new GameOperationException($"'{target.Name}' no longer exists.");
                area.CheckMovable(target);
                var parent = change.Path.Contains('/') ? change.Path[..(change.Path.LastIndexOf('/') + 1)] : "";
                var old = Same(target.Name, change.OldName) && OperatingSystem.IsWindows()
                    ? Path.Combine(Path.GetDirectoryName(target.Full)!, change.OldName!)
                    : area.FindPlace(parent + change.OldName, isKnown: true).Full;
                if (!Same(target.Full, old) && (File.Exists(old) || Directory.Exists(old)))
                    throw new GameOperationException($"There is something else called '{change.OldName}' now.");
                Move(target.Full, old);
                break;

            case FileChangeKind.Added:
                if (exists)
                {
                    area.CheckMovable(target);
                    KeepByMoving(server, target, request.User);
                }

                break;

            case FileChangeKind.Deleted when change.IsFolder:
                if (exists)
                    throw new GameOperationException($"There is something else called '{target.Name}' now.");
                Move(history.Kept(serverId, change.Id), target.Full);
                break;

            default:
                if (Directory.Exists(target.Full))
                    throw new GameOperationException($"There is a folder called '{target.Name}' now.");
                Replace(server, target, history.Kept(serverId, change.Id), request.User, recordNew: false);
                break;
        }

        var index = history.Load(serverId);
        index.Changes.RemoveAll(c => c.Id == change.Id);
        history.Save(serverId, index);
        history.Remove(serverId, change.Id);
        return true;
    });

    private void Place(ManagedServer server, FileArea area, AreaPath file, string id, FileChangeRequest request)
    {
        var serverId = server.Definition.Id;
        DropWaiting(serverId, w => Same(w.Path, file.Relative));
        if (request.AtNextStart && area.IsServerOn)
        {
            var index = history.Load(serverId);
            index.Waiting.Add(new WaitingFile { Id = id, Path = file.Relative, User = request.User });
            history.Save(serverId, index);
            return;
        }

        try
        {
            Replace(server, file, history.Kept(serverId, id), request.User);
        }
        finally
        {
            history.Remove(serverId, id);
        }
    }

    /// <summary>Gives a file new content in one step, after keeping what it had.</summary>
    /// <param name="recordNew">Whether a file that didn't exist yet counts as a change of its own.</param>
    private void Replace(ManagedServer server, AreaPath target, string source, string? user, bool recordNew = true)
    {
        var serverId = server.Definition.Id;
        var id = history.NewId(serverId);
        var exists = File.Exists(target.Full);
        var temporary = target.Full + FileArea.Unfinished;
        try
        {
            if (exists)
                SE1WorldCopy.CopyFile(target.Full, history.Kept(serverId, id));
            File.Copy(source, temporary, overwrite: true);
            File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow);
            FileTools.MoveOver(temporary, target.Full);
        }
        catch
        {
            history.Remove(serverId, id);
            File.Delete(temporary);
            throw;
        }

        if (exists || recordNew)
        {
            history.Add(serverId, new FileChange
            {
                Id = id,
                Path = target.Relative,
                Kind = exists ? FileChangeKind.Changed : FileChangeKind.Added,
                AtUtc = DateTime.UtcNow,
                User = user,
                Size = exists ? new FileInfo(history.Kept(serverId, id)).Length : 0
            });
        }
    }

    private void KeepByMoving(ManagedServer server, AreaPath path, string? user)
    {
        var serverId = server.Definition.Id;
        var id = history.NewId(serverId);
        var isFolder = Directory.Exists(path.Full);
        var size = isFolder
            ? new DirectoryInfo(path.Full).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
            : new FileInfo(path.Full).Length;
        Move(path.Full, history.Kept(serverId, id));
        history.Add(serverId, new FileChange
        {
            Id = id, Path = path.Relative, Kind = FileChangeKind.Deleted, IsFolder = isFolder, AtUtc = DateTime.UtcNow, User = user, Size = size
        });
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to);
    }

    #endregion

    #region The next start

    /// <summary>Puts the waiting versions in place. Runs after the old process has ended and before the new one starts.</summary>
    public void ApplyWaiting(ManagedServer server)
    {
        if (server.Game is not IServerFiles)
            return;

        try
        {
            ApplyAll(server);
        }
        catch (Exception ex)
        {
            // The server can still start with the files it has.
            logger.LogError(ex, "Couldn't change the files of {Server} that waited for its start", server.Definition.Name);
        }
    }

    private void ApplyAll(ManagedServer server) =>
        Work(server, area =>
        {
            var serverId = server.Definition.Id;
            foreach (var waiting in Waiting(server))
            {
                try
                {
                    var target = area.FindPlace(waiting.Path);
                    Replace(server, target, history.Kept(serverId, waiting.Id), waiting.User);
                    DropWaiting(serverId, w => w.Id == waiting.Id);
                    logger.LogInformation("Changed {File} of {Server}, which waited for its start", waiting.Path, server.Definition.Name);
                }
                catch (GameOperationException ex)
                {
                    // Its folder is gone, for example because the world was deleted.
                    logger.LogWarning("Didn't change {File} of {Server}: {Reason}", waiting.Path, server.Definition.Name, ex.Message);
                    DropWaiting(serverId, w => w.Id == waiting.Id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(ex, "Couldn't change {File} of {Server}. The next start tries again", waiting.Path, server.Definition.Name);
                }
            }

            return true;
        });

    private List<WaitingFile> Waiting(ManagedServer server) => history.Load(server.Definition.Id).Waiting;

    private void DropWaiting(string serverId, Predicate<WaitingFile> which)
    {
        var index = history.Load(serverId);
        var dropped = index.Waiting.FindAll(which);
        if (dropped.Count == 0)
            return;

        index.Waiting.RemoveAll(which);
        history.Save(serverId, index);
        foreach (var file in dropped)
            history.Remove(serverId, file.Id);
    }

    private void CheckNothingWaits(ManagedServer server, AreaPath path)
    {
        if (Waiting(server).Any(w => Same(w.Path, path.Relative) || w.Path.StartsWith(path.Relative + "/", StringComparison.OrdinalIgnoreCase)))
            throw new GameOperationException("A saved change waits for the next start. Open the file and cancel that change first.");
    }

    #endregion

    #region Backups

    /// <summary>Copies the files that belong to the whole server, for a backup of one of its worlds. Returns false when there are none.</summary>
    public bool CopyForBackup(ManagedServer server, string destination)
    {
        if (server.Game is not IServerFiles)
            return false;

        return Work(server, area =>
        {
            var copied = false;
            foreach (var folder in area.Rules.BackupFolders)
            {
                var start = new AreaPath(folder, folder.Length == 0 ? store.DataDirectory(server.Definition.Id) : Path.Combine(store.DataDirectory(server.Definition.Id), folder));
                if (Directory.Exists(start.Full))
                    Copy(start, inside: folder.Length > 0);
            }

            return copied;

            void Copy(AreaPath folder, bool inside)
            {
                foreach (var entry in area.List(folder))
                {
                    var path = area.Child(folder, entry.Name);
                    if (entry is DirectoryInfo)
                    {
                        if (inside)
                            Copy(path, inside: true);
                        continue;
                    }

                    if (!area.Rules.IsBackedUp(path.Relative) || entry is not FileInfo { Length: <= MaxBackedUpFile })
                        continue;

                    try
                    {
                        var target = Path.Combine(destination, path.Relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        SE1WorldCopy.CopyFile(path.Full, target);
                        copied |= File.Exists(target);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // The world matters more than one of these.
                        logger.LogWarning("Left {File} of {Server} out of the backup: {Reason}", path.Relative, server.Definition.Name, ex.Message);
                    }
                }
            }
        });
    }

    /// <summary>Puts back the files from a backup. Files that came later stay. The server must be off.</summary>
    public void RestoreFromBackup(ManagedServer server, string source)
    {
        if (server.Game is not IServerFiles || !Directory.Exists(source))
            return;

        Work(server, area =>
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
                if (!area.Rules.IsBackedUp(relative) || area.IsHidden(relative))
                    continue;

                // The mod's folder may be gone by now.
                if (relative.LastIndexOf('/') is var slash and > 0)
                    Directory.CreateDirectory(Path.Combine(store.DataDirectory(server.Definition.Id), relative[..slash]));
                var target = area.FindPlace(relative, isKnown: true);
                DropWaiting(server.Definition.Id, w => Same(w.Path, target.Relative));
                File.Copy(file, target.Full + FileArea.Unfinished, overwrite: true);
                FileTools.MoveOver(target.Full + FileArea.Unfinished, target.Full);
            }

            return true;
        });
    }

    /// <summary>Forgets the changes that wait inside a folder that was just replaced.</summary>
    public void DropWaitingIn(ManagedServer server, string folder)
    {
        if (server.Game is not IServerFiles)
            return;

        var relative = Path.GetRelativePath(store.DataDirectory(server.Definition.Id), folder).Replace('\\', '/') + "/";
        Work(server, _ =>
        {
            DropWaiting(server.Definition.Id, w => w.Path.StartsWith(relative, StringComparison.OrdinalIgnoreCase));
            return true;
        });
    }

    #endregion

    public void Forget(string serverId)
    {
        history.DeleteAll(serverId);
        _locks.TryRemove(serverId, out _);
    }

    private T Work<T>(ManagedServer server, Func<FileArea, T> work)
    {
        if (server.Game is not IServerFiles game)
            throw new GameOperationException($"The files of {server.Game.Descriptor.Name} can't be shown yet.");

        var id = server.Definition.Id;
        var locker = _locks.GetOrAdd(id, _ => new Locker());
        lock (locker)
        {
            if (!locker.IsCleanedUp)
            {
                history.CleanUp(id);
                locker.IsCleanedUp = true;
            }

            try
            {
                var rules = game.GetFileRules(server.CreateContext(), server.CurrentWorld, server.Definition.Plugins);
                return work(new FileArea(store.DataDirectory(id), rules, server.IsActive));
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.LogWarning(ex, "No access to a file of {Server}", server.Definition.Name);
                throw new GameOperationException("The machine doesn't allow that for this file.", ex);
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Couldn't work on a file of {Server}", server.Definition.Name);
                throw new GameOperationException(server.IsActive
                    ? "The file is in use. Try again in a moment, or stop the server first."
                    : "The file couldn't be read or written. The manager's log has the details.", ex);
            }
        }
    }

    /// <summary>Finds a file, which may also be a new one that waits for the next start.</summary>
    private AreaPath FindFile(ManagedServer server, FileArea area, string path)
    {
        var file = area.FindPlace(path, isKnown: true);
        if (Directory.Exists(file.Full))
            throw new GameOperationException("That is a folder and not a file.");
        return File.Exists(Shown(server, file)) ? file : throw new GameOperationException($"'{file.Name}' no longer exists.");
    }

    private static void CheckNotLocked(FileArea area, AreaPath file)
    {
        if (area.Locked(file.Relative) is { } locked)
            throw new GameOperationException(locked);
    }

    private string FindUpload(string serverId, string id)
    {
        var index = history.Load(serverId);
        return Guid.TryParseExact(id, "N", out _) && index.Changes.All(c => c.Id != id) && index.Waiting.All(w => w.Id != id)
            && File.Exists(history.Kept(serverId, id))
                ? history.Kept(serverId, id)
                : throw new GameOperationException("The upload was interrupted. Try again.");
    }

    /// <summary>The version that people see: the one that waits for the next start, or else the file itself.</summary>
    private string Shown(ManagedServer server, AreaPath file) =>
        Waiting(server).FirstOrDefault(w => Same(w.Path, file.Relative)) is { } waiting ? history.Kept(server.Definition.Id, waiting.Id) : file.Full;

    /// <summary>The name of the mod or plugin whose folder this is in.</summary>
    private static string? LabelOf(FileArea area, string relative)
    {
        for (var path = relative; ; path = path[..path.LastIndexOf('/')])
        {
            if (area.Rules.Labels.TryGetValue(path, out var label))
                return label;
            if (!path.Contains('/'))
                return null;
        }
    }

    private static byte[] ReadAll(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var data = new MemoryStream();
        file.CopyTo(data);
        return data.ToArray();
    }

    private static string Stamp(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The text of a file, and how to write it back the way it was.</summary>
internal sealed record TextFormat(string Text, Encoding Encoding, bool HasMark, bool IsWindows)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    public static TextFormat Standard { get; } = new("", Utf8, HasMark: false, IsWindows: true);

    /// <summary>Returns null when it isn't text.</summary>
    public static TextFormat? Decode(byte[] data)
    {
        Encoding[] marked = [Utf8, new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true)];
        var encoding = marked.FirstOrDefault(e => data.AsSpan().StartsWith(e.GetPreamble()));
        try
        {
            var skip = encoding?.GetPreamble().Length ?? 0;
            var text = (encoding ?? Utf8).GetString(data, skip, data.Length - skip);
            return text.Contains('\0')
                ? null
                : new TextFormat(text.Replace("\r\n", "\n").Replace('\r', '\n'), encoding ?? Utf8, encoding != null, text.Contains("\r\n") || !text.Contains('\n'));
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    public byte[] Encode(string text)
    {
        var data = Encoding.GetBytes(IsWindows ? text.Replace("\r\n", "\n").Replace("\n", "\r\n") : text.Replace("\r\n", "\n"));
        return HasMark ? [.. Encoding.GetPreamble(), .. data] : data;
    }
}

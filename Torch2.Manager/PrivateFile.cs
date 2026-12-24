using System.Security.AccessControl;
using System.Security.Principal;

namespace Torch2.Manager;

/// <summary>Writes files that hold secrets, so other users of the computer can't read them.</summary>
public static class PrivateFile
{
    /// <summary>Replaces the file in one step, so a crash never leaves half of it.</summary>
    public static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.Delete(temporary);
        using (var stream = Create(temporary))
        using (var writer = new StreamWriter(stream))
            writer.Write(content);

        File.Move(temporary, path, overwrite: true);
    }

    private static FileStream Create(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
        }

        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        // Administrators and SYSTEM are included so a machine can be enrolled by hand and then run as a service.
        IdentityReference[] allowed =
        [
            WindowsIdentity.GetCurrent().User!,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
        ];
        foreach (var identity in allowed)
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, AccessControlType.Allow));

        return new FileInfo(path).Create(
            FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, security);
    }
}

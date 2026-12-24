using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Torch2.API.Steam;

/// <summary>Reads the lines another program adds to a log file, starting from where the file ends now.</summary>
internal sealed class LogFollower
{
    private readonly string _path;
    private long _position;

    public LogFollower(string path)
    {
        _path = path;
        _position = File.Exists(path) ? new FileInfo(path).Length : 0;
    }

    /// <summary>Returns the lines added since the last call. A line without its end yet is kept for later.</summary>
    public List<string> ReadNew(bool includeUnfinished = false)
    {
        try
        {
            if (!File.Exists(_path))
                return [];

            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length < _position)
                _position = 0; // The program started a new file.

            file.Position = _position;
            var bytes = new byte[file.Length - _position];
            var read = 0;
            for (int count; (count = file.Read(bytes, read, bytes.Length - read)) > 0;)
                read += count;
            var end = includeUnfinished ? read : Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, read - 1), read) + 1;
            _position += end;
            return Encoding.UTF8.GetString(bytes, 0, end)
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // The next call tries again.
        }
    }
}

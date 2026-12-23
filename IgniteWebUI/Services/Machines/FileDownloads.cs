using IgniteAPI.Machines;
using Microsoft.Net.Http.Headers;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>What every download of a file from a machine needs.</summary>
    public static class FileDownloads
    {
        /// <summary>Writes a file piece by piece, so it never has to fit in memory. Returns false when the rest can't be read any more.</summary>
        /// <param name="part">The file's first piece.</param>
        /// <param name="readAsync">Gets the piece that starts at an offset.</param>
        public static async Task<bool> CopyAsync(FilePart? part, Func<long, Task<FilePart?>> readAsync, Stream target, CancellationToken ct)
        {
            // The file can grow in the meantime. People get what was there when they asked.
            var size = part?.Size ?? 0;
            for (long offset = 0; offset < size;)
            {
                if (part is not { Data.Length: > 0 })
                    return false;

                var count = (int)Math.Min(size - offset, part.Data.Length);
                await target.WriteAsync(part.Data.AsMemory(0, count), ct);
                offset += count;
                if (offset < size)
                    part = await readAsync(offset);
            }

            return true;
        }

        public static void SetHeaders(HttpResponse response, string type, string fileName)
        {
            response.ContentType = type;
            response.Headers.CacheControl = "no-store";
            response.Headers.XContentTypeOptions = "nosniff";
            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(FileName(fileName));
            response.Headers.ContentDisposition = disposition.ToString();
        }

        // Written out, because Linux allows characters that Windows can't save. Dots alone would lead to another folder.
        public static string FileName(string name) =>
            string.Concat(name.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.') is { Length: > 0 } safe ? safe : "_";
    }
}

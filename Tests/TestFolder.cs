using System;
using System.IO;
using System.Threading;

/// <summary>Shared by the test projects.</summary>
internal static class TestFolder
{
    /// <summary>
    /// Deletes a test's folder. A virus scanner can hold a new file for a moment, so this tries for a while. It still
    /// fails when a file stays in use, because then the tested code didn't let go of it.
    /// </summary>
    public static void Delete(string folder)
    {
        for (var tries = 1; Directory.Exists(folder); tries++)
        {
            try
            {
                Directory.Delete(folder, true);
                return;
            }
            catch (IOException) when (tries < 100)
            {
                Thread.Sleep(100);
            }
        }
    }
}

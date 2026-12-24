using System;
using System.Collections.Generic;

namespace Torch2.API.Imports
{
    /// <summary>What the website asks a manager for when it imports a server.</summary>
    public static class ImportOperations
    {
        public const string Prefix = "import.";

        /// <summary>Takes an <see cref="ImportRequest"/> and answers with an <see cref="ImportLook"/>. Changes nothing.</summary>
        public const string Look = Prefix + "look";

        /// <summary>Takes an <see cref="ImportPluginRequest"/> and answers with a <see cref="Machines.FilePart"/> of the plugin's zip.</summary>
        public const string ReadPlugin = Prefix + "plugin";

        /// <summary>Takes a <see cref="StartImportRequest"/>. The copying goes on after the answer, which is an <see cref="ImportStatus"/>.</summary>
        public const string Start = Prefix + "start";

        /// <summary>Answers with the <see cref="ImportStatus"/> of the last import, or nothing.</summary>
        public const string GetStatus = Prefix + "status";

        public const string Cancel = Prefix + "cancel";
    }

    /// <summary>A kind of server that a manager can import.</summary>
    public class ImporterInfo
    {
        public string Id { get; set; } = "";

        /// <summary>Such as "Torch", for "Import from Torch".</summary>
        public string Name { get; set; } = "";

        /// <summary>Which folder somebody has to give.</summary>
        public string FolderHint { get; set; } = "";
    }

    public class ImportRequest
    {
        public string Importer { get; set; } = "";
        public string Folder { get; set; } = "";
    }

    public class ImportPluginRequest : ImportRequest
    {
        public string PluginId { get; set; } = "";
        public long Offset { get; set; }
    }

    public class StartImportRequest : ImportRequest
    {
        public string Name { get; set; } = "";
        public List<string> Worlds { get; set; } = new();

        /// <summary>The names from <see cref="ImportPreview.Files"/>.</summary>
        public List<string> Files { get; set; } = new();
    }

    public class ImportLook
    {
        /// <summary>The folders to choose from, when there are several servers. Otherwise there is a preview.</summary>
        public List<string> Folders { get; set; } = new();
        public ImportPreview? Preview { get; set; }
    }

    public class ImportPreview
    {
        public string Folder { get; set; } = "";
        public string DataFolder { get; set; } = "";
        public string Name { get; set; } = "";
        public List<ImportWorld> Worlds { get; set; } = new();
        public List<ImportFile> Files { get; set; } = new();
        public List<ImportPlugin> Plugins { get; set; } = new();
        public List<string> Settings { get; set; } = new();
        public List<ImportNote> Notes { get; set; } = new();

        /// <summary>Why it can't be copied right now, or null.</summary>
        public string? Problem { get; set; }

        /// <summary>What can be used on the drive with the servers, in bytes.</summary>
        public long FreeSpace { get; set; }

        /// <summary>The add-on that the plugins need, or empty.</summary>
        public string AddOn { get; set; } = "";
        public string GameId { get; set; } = "";
    }

    public class ImportWorld
    {
        public string Name { get; set; } = "";
        public long Size { get; set; }
        public DateTime SavedUtc { get; set; }
        public bool IsActive { get; set; }
    }

    public class ImportFile
    {
        public string Name { get; set; } = "";
        public long Size { get; set; }
        public bool NamesOldFolder { get; set; }
    }

    public class ImportPlugin
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public bool IsActive { get; set; }
        public string? Problem { get; set; }
        public bool CanImport { get; set; } = true;
    }

    public class ImportNote
    {
        public string Text { get; set; } = "";

        /// <summary>True when it only matters for a server without plugins.</summary>
        public bool OnlyWithoutPlugins { get; set; }
    }

    public class ImportStatus
    {
        public string Id { get; set; } = "";
        public bool IsRunning { get; set; }
        public long Copied { get; set; }
        public long Total { get; set; }

        /// <summary>What is being copied.</summary>
        public string Step { get; set; } = "";

        /// <summary>Why it stopped, or null.</summary>
        public string? Problem { get; set; }

        /// <summary>The new server, once it exists.</summary>
        public string ServerId { get; set; } = "";
        public List<string> Notes { get; set; } = new();
    }
}

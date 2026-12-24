using System.Collections.Generic;
using System.Text.Json;
using Torch2.API.Games;

namespace Torch2.API.Plugins
{
    /// <summary>What a plugin put on one of its pages. The website draws it.</summary>
    public class PageModel
    {
        public string Title { get; set; } = "";
        public int RefreshSeconds { get; set; }
        public List<PageBlock> Blocks { get; set; } = new();
    }

    public enum PageBlockKind
    {
        Heading,
        Text,
        Info,
        Success,
        Warning,
        Error,
        Values,
        Table,
        Buttons,
        Form
    }

    public class PageBlock
    {
        public PageBlockKind Kind { get; set; }

        /// <summary>The text itself, the title of a form, or what an empty table says.</summary>
        public string Text { get; set; } = "";

        /// <summary>The columns of a table.</summary>
        public List<string> Columns { get; set; } = new();

        /// <summary>The rows of a table. For values, each row has a label and a value.</summary>
        public List<PageRow> Rows { get; set; } = new();

        /// <summary>The buttons, or the one that sends a form.</summary>
        public List<PageButton> Buttons { get; set; } = new();

        public List<SettingField> Fields { get; set; } = new();
        public Dictionary<string, JsonElement> Values { get; set; } = new();
    }

    public class PageRow
    {
        public string Key { get; set; } = "";
        public List<string> Cells { get; set; } = new();
        public List<PageButton> Buttons { get; set; } = new();
    }

    public class PageButton
    {
        /// <summary>Finds the button again when it is pressed, on a page that may have changed since.</summary>
        public string Id { get; set; } = "";

        public string Label { get; set; } = "";
        public string? Confirm { get; set; }
        public bool Destructive { get; set; }
    }

    public class PageRequest : PluginUserRequest
    {
        public string PageId { get; set; } = "";
    }

    public class PageActionRequest : PageRequest
    {
        public string ButtonId { get; set; } = "";
        public Dictionary<string, JsonElement> Values { get; set; } = new();
    }

    public class PageActionResult
    {
        public string? Message { get; set; }

        /// <summary>The page as it is after the action.</summary>
        public PageModel Page { get; set; } = new();
    }

    /// <summary>A call from a plugin's part of the website to its part on the server.</summary>
    public class PluginCall : PluginUserRequest
    {
        public string Name { get; set; } = "";
        public JsonElement Payload { get; set; }
    }

    /// <summary>Something a plugin on a server sent to its part of the website.</summary>
    public class PluginMessage
    {
        public string PluginId { get; set; } = "";
        public string Name { get; set; } = "";
        public JsonElement Payload { get; set; }
    }
}

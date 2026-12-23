namespace IgniteWebUI.Widgets;

/// <summary>
/// Makes a component available as a dashboard widget. The component inherits <see cref="WidgetBase"/> and only draws
/// its content, because the dashboard draws the frame, the title and the settings.
/// </summary>
/// <param name="id">Unique and permanent, because saved dashboards use it. For example "myplugin.votes".</param>
/// <param name="name">What users see.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WidgetAttribute(string id, string name) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; set; } = "";
    public string Icon { get; set; } = MudBlazor.Icons.Material.Filled.Widgets;

    /// <summary>Its group in the list of widgets, such as one of <see cref="WidgetCategories"/>. A plugin's name when empty.</summary>
    public string Category { get; set; } = "";

    /// <summary>False when users should only pick from its <see cref="ReadyWidgetAttribute"/>s.</summary>
    public bool Listed { get; set; } = true;

    /// <summary>The first size, in columns out of <see cref="WidgetLayout.Columns"/> and rows of 72 pixels.</summary>
    public int Width { get; set; } = 4;
    public int Height { get; set; } = 3;

    public int MinWidth { get; set; } = 2;
    public int MinHeight { get; set; } = 2;

    /// <summary>The page with more about this, for example "/logs".</summary>
    public string? Link { get; set; }
}

/// <summary>
/// Adds a ready-made version of a widget to the list users pick from. Users can still change its settings.
/// </summary>
/// <param name="name">What users see in the list and as its title.</param>
/// <param name="settings">Names of settings, each followed by its value.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ReadyWidgetAttribute(string name, params object[] settings) : Attribute
{
    public string Name { get; } = name;
    public object[] Settings { get; } = settings;
    public string Description { get; set; } = "";

    /// <summary>The widget's own icon when empty.</summary>
    public string Icon { get; set; } = "";
}

public static class WidgetCategories
{
    public const string OneServer = "One server";
    public const string AllServers = "All servers";
    public const string LogsAndChat = "Logs and chat";
    public const string Other = "Other";

    internal static readonly string[] Order = [OneServer, AllServers, LogsAndChat, Other];
}

/// <summary>
/// Lets users change this property for each widget. It also needs [Parameter]. It can be a bool, int, double, string or
/// enum, and the value it starts with is the default.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class WidgetSettingAttribute(string label) : Attribute
{
    public string Label { get; } = label;

    /// <summary>An <see cref="IWidgetOptions"/> that lists what a string can be, such as the servers.</summary>
    public Type? Options { get; set; }

    /// <summary>What users see for no choice.</summary>
    public string Empty { get; set; } = "None";

    /// <summary>The widget can't show anything until this has a value.</summary>
    public bool Required { get; set; }

    /// <summary>Shows a larger box for text.</summary>
    public bool Multiline { get; set; }
}

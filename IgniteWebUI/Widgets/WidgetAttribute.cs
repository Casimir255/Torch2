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

    /// <summary>The first size, in columns out of <see cref="WidgetLayout.Columns"/> and rows of 72 pixels.</summary>
    public int Width { get; set; } = 4;
    public int Height { get; set; } = 3;

    public int MinWidth { get; set; } = 2;
    public int MinHeight { get; set; } = 2;

    /// <summary>The page with more about this, for example "/logs".</summary>
    public string? Link { get; set; }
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

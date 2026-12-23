namespace IgniteWebUI.PluginPages;

/// <summary>
/// Makes a component of a plugin's website part a page on every server that uses the plugin. The component inherits
/// <see cref="PluginPageBase"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PluginPageAttribute(string title) : Attribute
{
    public string Title { get; } = title;

    /// <summary>Where the page comes when a plugin has more than one. Lower is first.</summary>
    public int Order { get; set; }
}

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

    /// <summary>
    /// The id of the permission in plugin.json that somebody needs to open the page. Without it, they need "Use plugin
    /// pages". The plugin on the server checks its calls itself.
    /// </summary>
    public string Permission { get; set; } = "";
}

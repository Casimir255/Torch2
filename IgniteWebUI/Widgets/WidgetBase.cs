using IgniteWebUI.Components.Shared;
using IgniteWebUI.Models.Contexts;
using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.Widgets;

/// <summary>The base of every dashboard widget.</summary>
public abstract class WidgetBase : RefreshingComponent
{
    /// <summary>The server whose page this is on, or null on the home page.</summary>
    [CascadingParameter] public InstanceContext? Page { get; set; }

    /// <summary>The chosen server, or the page's own server when none is chosen.</summary>
    protected string ServerOrPage(string chosen) => chosen.Length > 0 ? chosen : Page?.InstanceId ?? "";
}

using Torch2.Web.Components.Shared;
using Torch2.Web.Models.Contexts;
using Microsoft.AspNetCore.Components;

namespace Torch2.Web.Widgets;

/// <summary>The base of every dashboard widget.</summary>
public abstract class WidgetBase : RefreshingComponent
{
    /// <summary>The server whose page this is on, or null on the home page.</summary>
    [CascadingParameter] public InstanceContext? Page { get; set; }

    /// <summary>The chosen server, or the page's own server when none is chosen.</summary>
    protected string ServerOrPage(string chosen) => chosen.Length > 0 ? chosen : Page?.InstanceId ?? "";
}

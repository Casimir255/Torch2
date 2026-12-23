# Dashboard widgets

A plugin's part for the website can add widgets. It is a Razor class library that references `IgniteWebUI`. Every component that inherits `WidgetBase` and has `[Widget]` can be put on a [dashboard](Dashboards):

```razor
@inherits WidgetBase
@inject InstanceManager Servers
@attribute [Widget("myplugin.world", "World name", Width = 3, Height = 2)]

<p>@Servers.GetInstanceByID(ServerOrPage(Server))?.TargetWorld</p>

@code {
    [Parameter, WidgetSetting("Server", Options = typeof(ServerOptions), Empty = "Choose a server", Required = true)]
    public string Server { get; set; } = "";
}
```

- The website draws the frame, and builds the settings form from the `[WidgetSetting]` properties.
- To let users choose something other than a server, implement `IWidgetOptions`.
- Call `Refresh()` when there is something new to show.
- Container units such as `cqw` scale with the widget.
- `[ReadyWidget("Alpha votes", nameof(Site), "alpha")]` adds a version with its settings already filled in.

## Try it

Put the build output in `Plugins/<Name>/<Name>.dll` next to the website and restart it. To share it, make it the `web` part of a [plugin's zip file](Writing-a-plugin#the-zip-file).

It runs with the same rights as the website. `Tests/FakeWebPlugin` in the repository is a complete example.

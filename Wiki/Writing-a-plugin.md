# Writing a plugin

A plugin is a .NET Framework 4.8.1 library that references `Torch2.PluginsAPI`. [`Examples/WelcomePlugin`](https://github.com/Casimir255/Torch2/tree/main/Examples/WelcomePlugin) uses everything on this page and is a good start.

Working with an AI agent? Let it read the [plugin skill](https://github.com/Casimir255/Torch2/tree/main/skills/torch2-plugin) first. Copy that folder to where your tool looks for skills, or give the agent the link.

## A small plugin

This one greets players who join:

```csharp
using Torch2.PluginsAPI;

public sealed class HelloSettings
{
    [Setting("Greeting", Description = "{name} becomes the player's name")]
    public string Greeting { get; set; } = "Welcome, {name}!";
}

public sealed class HelloPlugin : ServerPlugin
{
    public HelloPlugin(ISettings<HelloSettings> settings, IPlayers players, IChat chat)
    {
        players.Joined += player =>
            chat.Send(settings.Value.Greeting.Replace("{name}", player.Name));
    }
}
```

The project file:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net481</TargetFramework>
    <LangVersion>12.0</LangVersion>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <!-- The server has this library itself. Change the path to where it is. -->
    <ProjectReference Include="..\Torch2\Torch2.PluginsAPI\Torch2.PluginsAPI.csproj" Private="false" />
    <None Include="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

And `plugin.json`:

```json
{
  "id": "hello",
  "name": "Hello",
  "version": "1.0.0",
  "description": "Greets players.",
  "author": "You",
  "game": "se1",
  "server": "HelloPlugin.dll",
  "apiVersion": 1
}
```

## Try it without a zip file

1. Build the project.
2. On the server's **Plugins** page, choose **Add from a folder** and enter the build output's folder on that server's machine.
3. Restart the server.

The server copies the folder at each start, so you can build again while it runs and then restart it.

## When your code runs

| Method of `ServerPlugin` | When |
|---|---|
| `StartingAsync` | Before the game is started, which waits for it. The place for patches. |
| `WorldLoaded` | The world has loaded. On the game's thread. |
| `WorldSaved` | The world was saved. Can be any thread. |
| `WorldClosing` | The world is about to close, and is still complete. |

Most of the game can only be used from its own thread. From anywhere else, use `IServer.RunOnGameThreadAsync`.

## What you can ask for

Put these in a constructor, and Torch2 fills them in:

| Type | What it is for |
|---|---|
| `IServer` | The server's name, world and folder, the game's thread, and restarting |
| `IPlayers` | Who is online, and who joins and leaves |
| `IChat` | Sending messages, and reading or blocking what players write |
| `ICommands` | Watching or stopping commands |
| `ILog` | Writing to the server's console |
| `ISettings<T>` | Your settings on this server |
| `IPluginInfo` | Your plugin's name, version and own folder |
| `IWebsite` | Talking with your own part of the website |

Classes of your own with `[PluginService]` can be asked for too. With `Shared = true`, plugins that depend on yours can also ask for them.

## Settings

`[Setting]` properties become a form on the website, for each server. They can be text, numbers, true or false, or an enum. Options include `Description`, `Group`, `Min`, `Max`, `Required`, `Multiline`, `Secret` and `NeedsRestart`.

![The settings of the example plugin](images/plugin-settings.png)

## Commands

```csharp
[Commands("hello", "Greetings")]
public sealed class HelloCommands(IChat chat)
{
    [Command("me", "Says hello to you", Rank = PlayerRank.Player)]
    public string Me(ICommandCaller caller) => $"Hello, {caller.Player?.Name ?? "console"}!";

    [Command("all", "Says something to everyone")]
    public void All(string message) => chat.Send(message);
}
```

Players type `!hello me` in the chat. In the console it is `hello me`. Only admins can use a command unless it sets another `Rank`.

## Pages on the website

The plugin says what is on a page, and the website draws it:

```csharp
[Page("Players", RefreshSeconds = 10)]
public sealed class PlayersPage(IPlayers players) : ServerPage
{
    public override void Build(PageBuilder page)
    {
        page.Value("Online", players.Online.Count);
        page.Table(players.Online, p => p.SteamId, table => table
            .Column("Name", p => p.Name)
            .Column("Rank", p => p.Rank),
            empty: "Nobody is online.");
    }
}
```

There are also headings, texts, messages, buttons and forms. `Build` runs again when somebody presses a button, so it shouldn't change anything itself.

![The page of the example plugin](images/plugin-page.png)

### Permissions

By default, people need **Use plugin pages** to open your pages. If only some people should do something, give your plugin its own permissions. Name them in `plugin.json` and set `apiVersion` to 2:

```json
"apiVersion": 2,
"permissions": [
  { "id": "view", "name": "See the bank", "description": "Open the plugin's page" },
  { "id": "reset", "name": "Reset accounts", "careful": "Can't be undone" }
]
```

Use `[Page("Bank", Permission = "view")]` for a whole page, and `if (page.User.Can("reset"))` around a button. Nobody can press a button that isn't on their page. Website owners turn the permissions on in their [roles](Roles-and-permissions#permissions-of-plugins). Never change an `id` after the first release, because roles store it.

### Your own components

For anything else, the website part can have a component that inherits `PluginPageBase` and has `[PluginPage]`. It talks to the server with `CallAsync` and `OnMessage`. The other side is `IWebsite.OnCall` and `IWebsite.Publish`.

## The zip file

```
plugin.json
server/   your library and the libraries it needs
web/      optional, the part for the website
```

- Leave out what the server has itself, such as `Torch2.PluginsAPI` and `0Harmony`.
- Every plugin gets the libraries in its own zip file, so two plugins can use different versions of one library.
- Name other plugins you need in `dependencies`, each with its `id` and `minVersion`. Plugins for the old Torch can't be named there.

Building the `Web` project of the example makes such a file.

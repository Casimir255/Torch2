---
name: torch2-plugin
description: Write, change, test and package server plugins for Torch2 (formerly called Ignite), the Space Engineers dedicated server manager with a website. Use it when someone wants a Torch2 plugin, chat or console commands, plugin settings, a plugin page on the website, or a Harmony patch on a Torch2 server, when a project references Torch2.PluginsAPI, or when such a plugin doesn't load.
license: Apache-2.0
---

# Torch2 plugins

A plugin is a .NET Framework 4.8.1 library that references `Torch2.PluginsAPI`. The server creates its classes and fills in their constructors. Settings, commands and website pages come from attributes, so there is nothing to register.

This isn't the old Torch. `TorchPluginBase`, `ITorchBase`, `manifest.xml`, `CommandModule`, `Persistent<T>` and WPF controls don't exist here. Torch2 can run old compiled Torch plugins through an add-on, but new plugins don't use any of that.

## Read when you need it

- [references/api.md](references/api.md): every interface, settings, commands, pages, events, and the limits of each. Read it before you write code.
- [references/game-code.md](references/game-code.md): the game's own DLLs, the game's thread, Harmony patches. Read it when the plugin uses `Sandbox.*` or `VRage.*`.
- [references/packaging.md](references/packaging.md): `plugin.json`, which DLLs to ship, libraries, other plugins as dependencies, versions.
- [references/testing.md](references/testing.md): running it on a server, logs, and what each error means.
- [assets/RemindersPlugin](assets/RemindersPlugin): a small complete plugin. Copy it as the start of a new one.

`Torch2.PluginsAPI.xml`, next to the DLL, explains most members. When it differs from this skill, it is right.

## Steps

1. **Find `Torch2.PluginsAPI.dll`.** It is next to `Torch2.SE1.exe`: in `Hosts\SE1` in the manager's folder, or in `Torch2.SE1\bin\Release` of a repository that was built. If you can't find it, ask where the manager is installed. It isn't on NuGet.
2. **Copy `assets/RemindersPlugin`** and rename the project, the namespace, and `id`, `name`, `author` and `server` in `plugin.json`. Set `Torch2Folder` in the project file.
3. **Write the plugin**, with the rules below.
4. **Build** with `dotnet build -c Release`. The .NET SDK is enough, on any system. This makes the folder `bin\Release\net481`, which a server can load as it is, and `bin\<name>.zip` for the website.
5. **Try it on a server** and read its log. A build that works says little, because the server only checks constructors, commands and settings when it loads the plugin. See [testing.md](references/testing.md). If you have no server, say that it wasn't tested.

## The shape of a plugin

```csharp
using Torch2.PluginsAPI;

namespace HelloPlugin
{
    public sealed class HelloSettings
    {
        [Setting("Greeting", Description = "{name} becomes the player's name")]
        public string Greeting { get; set; } = "Welcome, {name}!";
    }

    public sealed class HelloPlugin : ServerPlugin
    {
        public HelloPlugin(ISettings<HelloSettings> settings, IPlayers players, IChat chat) =>
            players.Joined += player => chat.Send(settings.Value.Greeting.Replace("{name}", player.Name));
    }

    [Commands("hello", "Greetings")]
    public sealed class HelloCommands(IChat chat)
    {
        [Command("all", "Says something to everyone")]
        public void All(string message) => chat.Send(message);
    }
}
```

## When code runs

| Moment | Thread | What to do there |
|---|---|---|
| Constructors of the plugin and its services | Not the game's | Keep what you were given, subscribe to events. The game doesn't exist yet. |
| `StartingAsync` | Not the game's | Patches, downloads, opening files. The server waits for it. |
| `WorldLoaded` | The game's | The first moment that the world and the players exist. Start timers here. |
| `WorldSaved` | Any | Save your own data together with the world. |
| `WorldClosing` | The game's | The world is still complete. Stop timers here. A small last save is fine. |
| `Dispose` of the plugin and its services | Any | Close files and connections. The world is gone. |

`WorldClosing` and `Dispose` don't run when the server crashes or is ended, so save data that matters when it changes.

## Rules that are easy to get wrong

- **Target `net481`**, not .NET 8 or later. C# 12 works, but `init`, `record` and `required` need types that this framework doesn't have. Use ordinary classes.
- **Don't ship what the server has**: `Torch2.PluginsAPI`, `0Harmony` and the game's DLLs. Use `Private="false"` on references, and `ExcludeAssets="runtime"` on the Harmony package.
- **One class for the start, one class with settings.** A second class that inherits `ServerPlugin`, or a second type in `ISettings<T>`, stops the plugin from loading. Use `Group` to divide settings.
- **Ask for things in public constructors.** There is no static `Instance`. A class of your own that others ask for needs `[PluginService]`. It is made once, when something first asks for it, so a service that nothing asks for never runs.
- **Read `settings.Value` each time.** A change on the website puts a new object there. Don't keep the old one.
- **Commands are for admins unless you say otherwise.** Set `Rank = PlayerRank.Player` for everyone's commands.
- **`caller.Player` is null in the console.** Handle that in every command that is about the player.
- **Touch the game only on its thread.** From timers, tasks and after an `await`, use `await server.RunOnGameThreadAsync(...)`. Never block that thread with `.Result`, `.Wait()`, `Thread.Sleep`, web requests or slow files, because the whole game stops.
- **Catch everything in timers, threads and `async void`.** The server catches errors in its own calls and events, but an exception there ends the server.
- **`Build` of a page must not change anything.** It runs for every refresh, and twice for each button.
- **Throw `PluginException` for a message to the user.** It is shown as it is. Any other exception shows a general message, and the details go to the log.
- **Store files in `IPluginInfo.DataFolder`**, which each server has for itself. It exists already when constructors run. Never write to `PackageFolder`, and don't use fixed paths, because many servers can run on one machine. [api.md](references/api.md) shows how to save safely.
- **Never change `id`** after the first release. It names the folder with the plugin's settings and data.

## Permissions

There are two kinds, and they have nothing to do with each other:

- **In the game**, `Rank` on a command and `Player.Rank`. Nothing else decides what a player may do there.
- **On the website**, roles like in Discord, with exceptions for each server. A plugin adds its own permissions to them.

To add one, name it in `plugin.json` and set `apiVersion` to 2:

```json
"apiVersion": 2,
"permissions": [
  { "id": "view", "name": "See the bank", "description": "Open the plugin's page" },
  { "id": "reset", "name": "Reset accounts", "description": "Take all money from a player", "careful": "Can't be undone" }
]
```

Then use its id, on a whole page or on a part of one:

```csharp
[Page("Bank", Permission = "view")]
public sealed class BankPage(IBank bank) : ServerPage
{
    public override void Build(PageBuilder page)
    {
        page.Value("Accounts", bank.All.Count);
        if (page.User.Can("reset"))
            page.Button("Reset everyone", () => { bank.Clear(); return "Done."; }, "Reset all accounts?", destructive: true);
    }
}
```

- Leaving out the button is the whole check. The page is built again when somebody presses it, so nobody can press a button that isn't on their page.
- The website shows the permissions on its Roles page and on each server's Access tab. They are off for everyone except administrators, until somebody turns them on.
- A page without `Permission` needs "Use plugin pages", which covers the pages of all plugins. Most plugins need nothing else. Add permissions only for what some people should have and others not.
- An id that isn't in `plugin.json` is an error, so a typing mistake shows at once.
- Never change an `id` after the first release, because roles store it.
- Plugin settings have a permission of their own on the website, for all plugins together.

## More

`Examples/WelcomePlugin` in the [Torch2 repository](https://github.com/Casimir255/Torch2) is a larger example, with stored data, tables, forms, and a part that runs in the website. For people, the wiki has [Writing a plugin](https://github.com/Casimir255/Torch2/wiki/Writing-a-plugin) and [Plugins](https://github.com/Casimir255/Torch2/wiki/Plugins).

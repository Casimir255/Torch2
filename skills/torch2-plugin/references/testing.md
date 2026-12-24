# Testing on a server

Test on a server that isn't used by players. The person has to do what is on the website, unless you can use it.

## Load it

**From the build output**, while making it:

1. On the server's **Plugins** page, choose **Add from a folder** and give the full path of the build output, such as `C:\Code\Bank\bin\Release\net481`. It has to be on the server's machine, and needs `plugin.json` next to the DLL. A network share doesn't work.
2. Start or restart the server.

The manager copies the folder at each start. So you can build while the server runs, and restart it to use the result. Plugins can't be reloaded without a restart.

**From the zip file**, as others will use it: add it on the main **Plugins** page, then choose it on the server's **Plugins** page, and restart. A changed package needs a new version.

## See whether it works

- The server's **Plugins** page says **Loaded**, **Didn't load** with the reason, or shows warnings.
- The log is `Logs\torch2-<yyyy-MM-dd>.log` in the server's data folder, which is `Data\Servers\<server's id>\data` in the manager's folder. The plugin's lines have its `name`. The game's own log is `Keen-<yyyy-MM-dd>.log` beside it. The website's Logs page shows both.
- `ILog.Debug` only shows on the website, not in the file.
- `Loaded the plugin <name> <version>` in the log means that constructors and `StartingAsync` worked. The world loads after that.
- The plugin's data is in `PluginData\<id>` in the server's data folder: `settings.json`, `description.json` (what the website shows) and its own files.

Search the log for the plugin's name and for `[ERROR` and `[WARN`, after every start.

## Run commands without the game

On the server's machine, in the folder with `Torch2.SE1.exe`:

```
Torch2.SE1 --servers
Torch2.SE1 --server "My server" bank give Bob 50
```

The Console page on the website does the same. The console may use every command, so ranks, `caller.Player`, `Joined` and chat messages can only be tried by a person in the game. Say which of those weren't tested.

## What errors mean

| Message | Cause |
|---|---|
| `Unable to resolve service for type 'X' while attempting to activate 'Y'` | Y's constructor asks for X. X needs `[PluginService]`, or with `As`, ask for that type. |
| `It has more than one class that derives from ServerPlugin` | Keep one, and make the others `[PluginService]` classes. |
| `It has more than one class with settings` | Two types are used in `ISettings<T>`. Put them in one class with groups. |
| `The setting X has the type Y, which can't be a setting` | See the types in [api.md](api.md). |
| `The command 'a b' can't take a X` | See the parameters in [api.md](api.md). |
| `There already are commands called 'x'` | Another plugin, or another class in this one, has the same word in `[Commands]`. |
| `It doesn't fit this server or its game version: ...` | A type can't be loaded: a missing DLL, or the game changed. |
| `It needs X, which isn't there` | A library is missing in the package. |
| `It brings X, but the server uses its own` | Use the server's version of the library. |
| `It needs the plugin X, which this server doesn't use` | Add that plugin to the server too. |
| `Its settings file ... has a mistake in it` | Somebody edited `settings.json` by hand. Correct it, or delete it for the defaults. |
| `<folder> has no plugin.json` | Wrong folder, or the project doesn't copy `plugin.json` to its output. |
| `The game isn't running yet` | A command, page or `RunOnGameThreadAsync` was used before the world loaded. |
| CS0246 for `ServerPlugin` or `Torch2` in a build | `Torch2Folder` in the project file is wrong. |

When a plugin fails, the server starts without it, unless **Required** is on.

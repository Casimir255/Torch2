# Packages, libraries and dependencies

## plugin.json

```json
{
  "id": "bank",
  "name": "Bank",
  "version": "1.2.0",
  "description": "Money for players.",
  "author": "You",
  "game": "se1",
  "server": "BankPlugin.dll",
  "apiVersion": 2,
  "permissions": [ { "id": "reset", "name": "Reset accounts", "description": "Take all money from a player", "careful": "Can't be undone" } ],
  "dependencies": [ { "id": "economy", "minVersion": "2.0.0" } ]
}
```

- `id`: starts with a letter, then letters, digits, `-`, `_` and dots, at most 64 characters. It never changes.
- `version`: two to four numbers, such as `1.2.0`. No `v`, and nothing like `-beta`. Raise it for each package you give to others.
- `server`: the name of the plugin's DLL, without a folder.
- `game`: leave it at `se1`.
- `apiVersion`: 2 when the plugin has `permissions`, and otherwise 1. A higher one needs a newer Torch2.
- `permissions`: what roles on the website can allow in this plugin, at most 50. `id` and `name` are needed. `careful` is a short warning next to it. See "Permissions" in [SKILL.md](../SKILL.md).
- `web`: only for a website part.

## The zip file

```
plugin.json
server/BankPlugin.dll
server/  the libraries it needs
web/     only for a website part
```

`plugin.json` has to be at the top, not in a folder. The zip can be at most 100 MB, and 500 MB unpacked. The example project makes it with each build.

## Which DLLs to ship

Ship the plugin's DLL and the libraries from NuGet that it uses, with the ones that they need. The build puts them all in the output folder.

Don't ship:

- `Torch2.PluginsAPI.dll`.
- `0Harmony.dll`. The server always uses its own, whatever version you ship.
- Anything from the game's `DedicatedServer64`, such as `Sandbox.Game.dll` and `VRage*.dll`.
- The DLL of a plugin that yours depends on. If it is there, it isn't used.

Libraries that come along with others, such as `System.Memory.dll`, can stay in the package even if the server has them.

How the server finds a library:

- Each plugin gets the libraries from its own folder, so two plugins can have different versions of one library.
- A library that the server itself has can come from the server. When the library isn't signed, as with Harmony, it always does. The Plugins page warns when the server's is older than yours.
- Native libraries belong next to the plugin's DLL, or in `runtimes\win-x64\native`.
- A missing library is a warning on the Plugins page and in the log, and code that uses it fails later. So read the warnings.

Use few libraries. Don't use NLog, use `ILog`.

## Depending on another plugin

1. Name it in `dependencies`. It then loads first, and the plugin doesn't load without it. The server has to use both plugins.
2. Reference its DLL with `Private="false"`.
3. Ask in a constructor for a type that it shares:

```csharp
// In the plugin "economy"
public interface IMoney { int Get(ulong steamId); }

[PluginService(As = typeof(IMoney), Shared = true)]
public sealed class Money : IMoney { public int Get(ulong steamId) => 0; }

// In the plugin "bank"
public sealed class BankPlugin(IMoney money) : ServerPlugin { }
```

- Without the entry in `dependencies`, its DLL isn't found.
- There are no optional dependencies.
- For a library that both have, the plugin gets the one of the plugin it depends on, when that has the same major version and isn't older. Otherwise it gets its own.
- Two plugins can't depend on each other.
- Plugins for the old Torch can't be named there.
- When others build on your plugin, they depend on your shared types. Changing those breaks them, so raise the version and tell people.

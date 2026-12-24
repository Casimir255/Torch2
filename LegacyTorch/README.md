# Torch for old plugins

Lets servers run plugins that were made for the old Torch, without changing or rebuilding them. Nothing outside this
folder refers to it. Torch2 builds and runs without it.

- `Torch/` is Torch's own source, from https://github.com/TorchAPI/Torch at commit
  `92afa6ca578dcab7a2d45078e8d041352139b868` (version 1.3.1.407). Its license is in `Torch/LICENSE`.
- `Torch2.LegacyTorch.Format/` lets the manager and the website read a Torch plugin's zip.
  Its `TorchServerImporter` reads whole Torch servers for the import. See [Torch2.API/Imports](../Torch2.API/Imports/README.md).
- `Torch2.LegacyTorch.Loader/` starts Torch inside of a server that has such plugins. Other servers never load it.
- `Torch2.LegacyTorch.Tests/` tests reading the zip files.

## What was changed in Torch

Files that were changed say so in their first line. The project files are new. These were removed, because a server
in Torch2 has no window, isn't started by Torch and isn't updated by it:

- Torch.Server: the windows and their themes (`Views`, `Themes`), `Program`, `ServerManager`, the
  Windows service, the console window's writers, `NativeMethods`, `ListBoxExtensions`, `SessionSettingsViewModel1`,
  the plugin list's view models, `Resources`, `Settings` and the icon
- Torch.Server: `Initializer` only keeps what plugins patch to notice a crash
- Torch.Server: `AnalyticsManager`, which reported servers to torchapi.com
- Torch.Server: `UpdateManager` and `GameUpdateManager`. The manager updates the game.
- Torch.Server: `WorldLoadExceptionPatch`. The server reports a world that can't be loaded itself.
- Torch: `TorchLauncher`, `DotEnv`, and `KeenLogPatch`, because the server already has the game's log
- Torch: `VRageGame` only keeps what plugins use. The server creates the game.
- All `packages.config` and `app.config` files

## What plugins get instead

- Torch's log targets `main`, `console` and `wpf`, which some plugins look for, lead to the server's own ones.
- Torch had NLog 4, and the server has a newer one. Calls to old methods that it doesn't have are changed while a
  plugin loads (`OldLogCalls`). The plugin's file stays as it is.
- Torch's window showed the plugins' settings pages. Some plugins fail without theirs, so the pages are still created,
  but never shown (`PluginControls`).
- When a plugin brings a library that only Torch2 has in a newer major version, such as YamlDotNet, it gets its own
  (`Libraries`).
- A plugin's manager that fails while the server starts only stops that plugin. In Torch it stopped the server.
- Answers that a command gives later, such as the results of Profiler, go to the server's log.

## Building

    dotnet build LegacyTorch/LegacyTorch.slnx -c Release

It needs the game's files in `Torch2.SE1/DedicatedServer64`, the same as Torch2.SE1.

## Installing on the website

The releases contain this for the manager on Windows. With programs built from this repository, build Torch2 first and then this folder, as above. The build puts it next to the manager in `Torch2.Manager/bin` and next to the website in `Torch2.Web/bin`. Restart both once, so that they can read Torch plugins.

Then open the machine's menu on the website's **Machines** page, choose **Add-ons** and install "Old Torch plugins". The same place updates and uninstalls it.

## Installing with the script

Build Torch2 first and close its programs. Then run this from the repository's folder:

    powershell -ExecutionPolicy Bypass -File LegacyTorch\Install.ps1

It builds this folder and copies the result next to the manager, the website and the `Torch2.SE1.exe` that the manager
is set up to start. Run it again after pulling changes. It uses the Release build. Add `-Configuration Debug` for the
other one, or `-Manager`, `-Website` and `-Server` for programs in other folders.

To do it by hand, the build puts two folders in `LegacyTorch/bin`:

- Copy `Loaders` next to the `Torch2.SE1.exe` that the manager starts, normally in `Hosts/SE1`.
- Copy `PluginFormats` next to the manager's program and next to the website's program.

## Uninstalling with the script

Remove the Torch plugins from your servers on the website first, because a server doesn't start without a plugin that is
required. Then close Torch2's programs and run this:

    powershell -ExecutionPolicy Bypass -File LegacyTorch\Install.ps1 -Uninstall

Worlds, plugins and their settings stay.

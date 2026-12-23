# Torch for old plugins

Lets servers run plugins that were made for the old Torch, without changing or rebuilding them. Nothing outside this
folder refers to it. Torch2 builds and runs without it.

- `Torch/` is Torch's own source, from https://github.com/TorchAPI/Torch at commit
  `92afa6ca578dcab7a2d45078e8d041352139b868` (version 1.3.1.407). Its license is in `Torch/LICENSE`.

## What was changed in Torch

Files that were changed say so in their first line. The project files are new. These were removed, because a server
in Torch2 has no window, isn't started by Torch and isn't updated by it:

- Torch.Server: the windows and their themes (`Views`, `Themes`), `Program`, `Initializer`, `ServerManager`, the
  Windows service, the console window's writers, `NativeMethods`, `ListBoxExtensions`, `SessionSettingsViewModel1`,
  the plugin list's view models, `Resources`, `Settings` and the icon
- Torch.Server: `AnalyticsManager`, which reported servers to torchapi.com
- Torch: `TorchLauncher`
- All `packages.config` and `app.config` files

## Building

    dotnet build LegacyTorch/Torch/Torch.Server/Torch.Server.csproj -c Release

It needs the game's files in `IgniteSE1/DedicatedServer64`, the same as IgniteSE1.

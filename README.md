# Torch2

Run your Space Engineers servers from your browser. Torch2 installs them, starts them, watches them and backs up their worlds, on one computer or on many.

![The Torch2 home page with several servers](Wiki/images/home.png)

> Torch2 is still in development. Parts of it can change between versions, so keep backups.

## What you can do

- **Run many servers from one website.** Start, stop, restart and update them, and see players, sim speed, processor and memory.
- **Go back when something breaks.** Worlds are backed up while the server runs, and before game updates and mod changes.
- **Change settings without editing files.** Every server and world setting is on a page with search.
- **Share mods and plugins.** Make a mod list or add a plugin once, then use it on any server.
- **Share the work.** Give helpers a role that says what they can see and do, on every server or only on some.
- **Keep servers up.** Scheduled restarts warn the players first, and a crashed or frozen server restarts by itself.
- **Make it yours.** Arrange your own dashboard, and write plugins with settings and pages on the website.

| | |
|---|---|
| ![All servers](Wiki/images/servers.png) | ![Backups of a world](Wiki/images/backups.png) |
| ![Settings of a server](Wiki/images/server-settings.png) | ![Performance of a server](Wiki/images/performance.png) |

## Get started

You need a Windows computer for the game servers, with about 10 GB of free disk space for the game.

1. Install the [.NET 10 runtimes](https://dotnet.microsoft.com/download/dotnet/10.0): **ASP.NET Core Runtime** for the website and **.NET Runtime** for the manager.
2. Download `Torch2-Website` and `Torch2-Manager-win-x64` from the [releases](https://github.com/Casimir255/Torch2/releases) and unzip each into its own folder.
3. Start `Torch2.Web.exe` and open `http://localhost:7076`. Create your account with the setup code from its window.
4. Follow the setup guide on the website. It connects the manager, creates a server and starts it.

[Installing](https://github.com/Casimir255/Torch2/wiki/Installing) has every step, and also covers a second computer, Linux and Docker.

### Docker

The website also runs in Docker, and so does the manager, with Windows containers for the game servers. The [Docker page](https://github.com/Casimir255/Torch2/wiki/Docker) has the commands.

## How it fits together

| Program | Where it runs | What it does |
|---|---|---|
| `Torch2.Web` | One place | The website |
| `Torch2.Manager` | Every computer with game servers | Installs, starts and watches the servers |
| `Torch2.SE1` | Started by the manager, Windows only | One Space Engineers server |

The manager connects out to the website, so only the game ports of your servers have to be open to players.

## Documentation

The [wiki](https://github.com/Casimir255/Torch2/wiki) explains every page. Good places to start:

- [Your first server](https://github.com/Casimir255/Torch2/wiki/Your-first-server)
- [Backups](https://github.com/Casimir255/Torch2/wiki/Backups)
- [Roles and permissions](https://github.com/Casimir255/Torch2/wiki/Roles-and-permissions)
- [Old Torch plugins](https://github.com/Casimir255/Torch2/wiki/Old-Torch-plugins)
- [Writing a plugin](https://github.com/Casimir255/Torch2/wiki/Writing-a-plugin)
- [Troubleshooting](https://github.com/Casimir255/Torch2/wiki/Troubleshooting)

## Building it yourself

You need Windows and the .NET 10 SDK. This downloads the game's files into a folder you choose, builds and tests everything, and puts the zip files in `Output`:

```powershell
powershell -ExecutionPolicy Bypass -File Build.ps1 -GameCache C:\Caches\torch2-se
```

See [CONTRIBUTING.md](CONTRIBUTING.md) before you send a change.

## Licence

Torch2 is licensed under the [Apache License 2.0](LICENSE).

The `LegacyTorch` folder contains code from [Torch](https://github.com/TorchAPI/Torch), which has [the same licence](LegacyTorch/Torch/LICENSE) and [its own notice](LegacyTorch/Torch/NOTICE). [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists the other software that Torch2 uses.

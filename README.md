# Torch2 (Web) WIP

**Torch Web** is a complete web-based management suite for hosting, monitoring, and controlling **Torch** instances for **Space Engineers**.

It provides a centralized control panel that lets server administrators manage multiple Torch instances from anywhere, without needing direct access to the host machine.

---

## 🚀 Features

- **Instance Management**  
  Start, stop, restart, configure and monitor multiple Torch instances from a single web interface.

- **Game Console**  
  Manage instances through console-level controls, including CLI commands, environment variables, and runtime configuration. Supports Docker (Windows containers for Space Engineers)

- **Web-Based Control Panel**  
  No RDP or local access required — manage your servers securely through your browser.

- **Dependency Injection & Plugin Services**  
  Uses DI containers to manage application services, enabling plugins to register, consume, and extend functionality without tight coupling.

- **Scalable & Modular**  
  Designed to grow with your infrastructure, whether you’re running one server or many. Easily adopt new instances on the fly.

- **Modern .NET Stack**  
  Built using ASP.NET and Blazor for a fast, responsive, and maintainable experience.



## 🔌 Running It

There are three programs:

| Program | Where it runs | What it does |
|---|---|---|
| `IgniteWebUI` | One place | The website |
| `IgniteManager` | Every machine with game servers, Windows or Linux | Installs, starts and watches any number of servers |
| `IgniteSE1` | Started by the manager, Windows only | One Space Engineers server |

The [releases](https://github.com/Casimir255/Torch2/releases) have a zip file for the website and one for the manager. They need the [.NET 10 runtimes](https://dotnet.microsoft.com/download/dotnet/10.0): ASP.NET Core for the website, and .NET for the manager.

1. Start the website and open `http://localhost:7076` on its computer. It listens on port 7076 on all of the computer's addresses, which `port` in `IgniteWebUI.yml` changes. On the first run its log shows a setup code, which you need to create the first account. After that a setup guide on the website leads you through the next steps. You can skip it, and it stays in the menu until a server has run.
2. The Windows zip file of the manager contains `IgniteSE1`. With a manager you built yourself, copy the `IgniteSE1` build output to `Hosts/SE1` in its folder, or change `sE1HostPath` in the manager's settings file.
3. On the **Machines** page, choose to add a machine, then run the command it shows on that machine: `IgniteManager enroll <website> <code>`. For a website without encryption on another computer the command ends with `--allow-http`, so only use it in a network you trust. The code works once. The machine gets its own key, and the website refuses managers without one.
4. Start `IgniteManager`, then create servers from the website. The manager connects out to the website, so only the game ports have to be open.

**Website settings** has what belongs to the website itself:

- **Secure address (HTTPS)**: choose a certificate, as a `.pfx` file or as the certificate and its key together (`.pem`, `.crt`, `.key`). After a restart the website also opens at `https://<its name>:7443`, which `httpsPort` in `IgniteWebUI.yml` changes. A later certificate is used at once. When something is wrong with it, `http://localhost:7076` on the website's computer always works.
- **Backup of this website**: the website copies its users, machines, mod lists, players, dashboards, plugins and settings every day to `Data/Backups` and keeps the last 7. **Download** saves how everything is right now. To restore one, close the website, unpack the zip file over the folder with `IgniteWebUI.yml`, and start it again. The certificate and plugins you put in the website's own `Plugins` folder aren't in it.

If nobody can sign in any more, run `IgniteWebUI reset-password <name>` on the website's computer. It shows a new password for that user.

To keep the manager running in the background:

- **Windows** (as administrator): `sc.exe create IgniteManager binPath= "C:\Ignite\IgniteManager.exe" start= auto`
- **Linux**: a systemd unit with `Type=notify` and `ExecStart=/opt/ignite/IgniteManager`. If you set `stopServersOnExit: false`, add `KillMode=process`, or systemd ends the servers together with the manager. If servers need longer than 90 seconds to save and stop, also set `TimeoutStopSec` to more than that.

### Settings of a machine

**Settings** on the Machines page changes a machine's name, how long its servers get to shut down, whether they keep running when the manager closes, and when the website warns about low disk space. They are used at once and saved in `manager.yml`. The other settings in that file, such as folders, can only be changed there, because a wrong value could cut the machine off.

### The manager's window

Type one of these in the manager's window and press Enter:

- `status` shows the servers and what they are doing.
- `stop` stops all servers safely, so worlds are saved. It also cancels restarts that are waiting after a crash.
- `kill` ends all servers at once, without saving. It asks first, and only `yes` within 30 seconds does it. It also works while `stop` is waiting for a server.
- `help` lists the commands.

They only affect servers of this manager. The manager keeps running afterwards, so you can start servers again from the website. Ctrl+C closes the manager, which also stops its servers safely unless `stopServersOnExit` is false. Closing the window ends only the manager: its servers keep running, and it finds them again when it starts.

A manager without a window, such as a service, takes no commands. In a container they work when it was started with `-it`, through `docker attach`.

### Docker

The files are in the `Docker` folder. Run these commands in the repository's main folder.

**The website** (Linux containers): `docker compose -f Docker/docker-compose.yml up -d --build`, then `docker compose -f Docker/docker-compose.yml logs website` shows the setup code. The `TORCH2_…` environment variables change its settings.

**The manager on Linux** can't run Space Engineers servers. Add `--profile manager` after `docker compose` to start it too.

**The manager with Space Engineers servers** needs Windows containers. Run `Build.ps1` first, then the two commands at the top of `Docker/Dockerfile.windows`. The game isn't in the image: the manager downloads it into the volume when you create a server. Publish the port of every server with `-p`.

To link a manager, run the command from the **Machines** page in its container, with an address of the website that the container can reach, then restart it:

- Linux: `docker compose -f Docker/docker-compose.yml exec manager ./IgniteManager enroll http://website:7076 <code> --allow-http`
- Windows: `docker exec torch2-manager IgniteManager.exe enroll <website> <code>`

Everything that has to be kept is in the `/data` volume (`C:\data` on Windows), so an update is a new image and a new container. The website has no encryption of its own there. Put a reverse proxy with HTTPS in front of it before you open it to the internet.

### Servers and worlds

Each world also has its own game settings, such as the number of players and the inventory size. **Settings** next to a world on the **Worlds** page shows them all, with search and a list of what differs from the default. They can be exported, imported from a file (also the game's own `Sandbox_config.sbc`, `Sandbox.sbc` or `SpaceEngineers-Dedicated.cfg`) and copied to other worlds. Changes count from the world's next start.

A server has one set of settings and one active world, which you choose on its **Settings** page. A new server creates its first world when it starts. For a second setup, add another server: servers on the same Steam branch share one copy of the game.

Settings of the game itself, such as the administrators or the message of the day, are used from the next start. The game keeps them in `Config/SpaceEngineers-Dedicated.cfg` in the server's data folder.

### Mod lists

Make a list once on the **Mod lists** page and use it for any world on any server. Paste workshop links, IDs or a whole collection to fill it, or start from the mods a world already has. Lists can be duplicated, merged and copied from.

- A world gets a copy of the list's mods. They go into the world the next time its server starts, in the order of the list.
- Editing a list doesn't change any world. The worlds that use it are marked, and you choose when to update them.
- Removing a mod also removes everything in the world that was built with it.

The manager downloads each Steam mod once, into `Mods` in its data folder, and all its servers load that copy. A new version gets a folder of its own, so servers that are running keep theirs until they start again. Mods from mod.io, and mods the manager can't get, are still downloaded by each server.

#### Updating from a version with profiles

Stop your servers, then update the website, the manager and the `IgniteSE1` copy in `Hosts/SE1` together. When the manager starts, it converts each server once:

- The profile that was in use becomes the server's settings.
- Every other profile becomes a server of its own, stopped, with a copy of its world and a free port.
- The old profiles move to `Backups` in the server's data folder. No world is changed or removed.

### Restarts

A server's **Settings** page has a restart schedule: after a number of minutes, or at fixed times of the day. Players are warned in the chat first. The game's own restart setting is off while the manager runs the server.

The manager also restarts a server after a crash, and when the game stops responding for 3 minutes. Turn that off for a server, and it only tells you. A server with a debugger attached is never seen as frozen.

### Backups

The manager backs up the active world while the server runs, and before game updates and mod changes. The **Backups** page goes back to one of them. **Download** in a backup's menu saves it as a zip file. Its `World` folder is the whole world. Its `Server` folder has the settings of mods and older plugins that belong to the whole server. They only go back when you tick that box.

Set a second backup folder there to get a copy of each backup on another drive or computer. If the manager runs as a Windows service, its account needs access to that folder. To use the copies after losing the first folder, copy the zip files to `Backups/<server's id>` in the manager's data folder.

### Files

The **Files** page of a server shows its folder, with shortcuts to the settings of its mods and plugins. You can edit, download, upload, rename and delete files there. **Recent changes** undoes any of that.

While the server is on you can choose **Save at next start**, because many mods and plugins overwrite their files when the server stops. The files of the world it runs can't be changed until it is off, apart from the mod settings in `Storage`. Files that Torch2 manages itself aren't shown, and programs can't be uploaded.

Everyone who can sign in can open these files, and some have passwords in them.

### Console commands

The **Console** page has a box to run commands on that server. `help` lists them.

`IgniteSE1.exe` can also send commands to a Space Engineers server that is already running, whether the manager or you started it. Run it on the same machine:

- `IgniteSE1 --servers` lists the running servers.
- `IgniteSE1 --server "My server" server status` runs one command. The server's ID works too.
- `IgniteSE1 --server "My server" --interactive` lets you type commands until `exit`.

Without `--server`, commands go to the server started by hand from the same folder. With arguments, `IgniteSE1` never starts a server. If the manager runs as a Windows service, use an administrator prompt.

### Adding a game

Implement `IGameModule` from `IgniteAPI/Games` in the manager. It says which settings a server has, how to install it and how to start it, and the website builds its forms from that. Settings that live in the game's own files go through `IGameSettings`, and anything only one game can do is an `IGameFeature`. A game server that uses `LinkClient` from `IgniteAPI/Links` can also report its state and log and take commands. It can ask the manager for things too, which the module answers through `IServerRequests`. Programs that need none of this can be listed under `apps` in the manager's settings file instead.


### Plugins

Add a plugin's zip file once, on the website's Plugins page. Then choose it on the Plugins page of each server that should use it. A machine downloads each version once, into `Plugins` in the manager's data folder, and all its servers load that copy. Everything else about a plugin is separate for each server, in `PluginData` in the server's data folder: its settings, its files and its pages on the website.

- For a plugin you are making, a zip file isn't needed: "Add from a folder", on the main Plugins page or a server's, loads it from a folder on that server's machine, such as a build output.
- Changes to the list count from the server's next start. Settings that don't need a restart work right away.
- When a plugin can't be loaded, the server starts without it and the website shows why. With "Required" on, the server doesn't start instead.
- "Update automatically" uses every new version that you add to the website, from the server's next start.
- Some plugins also have a part for the website. It is off until you turn it on on the Plugins page and restart the website, because it can do anything that the website can.

#### Add-ons

An add-on lets the servers of a game run plugins that were made for something else. The manager comes with them, but they are off. To turn one on, open the menu of a machine on the **Machines** page and choose **Add-ons**. All servers of the game on that machine share it, and use it from their next start. After an update of the manager, the same place offers to update the add-on.

A server that is using an add-on has to be stopped before the add-on can be updated or uninstalled. The website says which servers those are.

An add-on is a folder in `AddOns` next to the manager, with `addon.json` and a `.Loader.dll` that has an `IPluginLoader`. The folder's name is the format of the plugins it loads.

### Writing a plugin

A plugin is a .NET Framework 4.8.1 library that references `Torch2.PluginsAPI`. Its zip file has `plugin.json`, the library and what it needs in `server`, and optionally a part for the website in `web`. `Examples/WelcomePlugin` uses everything below, and building its `Web` project makes the zip file.

- A class that inherits `ServerPlugin` starts the plugin. `StartingAsync` runs before the game is created, and the server waits for it.
- Constructors can ask for `IServer`, `IChat`, `IPlayers`, `ICommands`, `ILog`, `IPluginInfo`, `IWebsite`, `ISettings<T>` and the plugin's own `[PluginService]` classes. With `Shared = true`, plugins that depend on this one can ask for them too.
- Every plugin gets the libraries in its own package, so two plugins can use different versions of the same library. What the server has itself, such as `0Harmony`, comes from the server. A warning on the Plugins page says when a library is missing, or when the server's is older than the plugin's.
- A plugin that names another one in `dependencies` uses that plugin's DLL, and its libraries when they have the same major version and aren't older. Plugins for the old Torch can't be named there.
- `[Setting]` properties become a form on the website, for each server.
- `[Commands]` classes work in the game's chat as `!name`, and in the console without the exclamation mark. Only admins can use a command, unless it sets another `Rank`.
- `[Page]` classes describe a page with values, tables, buttons and forms. The website draws it, so it needs no code there.
- For anything else, a component in the website part that inherits `PluginPageBase` and has `[PluginPage]` becomes a page of every server with the plugin. It talks to the server's part with `CallAsync` and `OnMessage`, which are `IWebsite.OnCall` and `IWebsite.Publish` on the other side.

To try a plugin without making a zip file, let the project copy `plugin.json` to its build output, and give that folder to "Add from a folder" on the server's Plugins page. The server copies the folder at each start, so you can build again while it runs, and then restart it. A website part can be tried in the same way as a widget, described below. With `plugin.json` in its folder, its pages show on the servers that use the plugin.

### Adding a dashboard widget

A website plugin is a Razor class library that references `IgniteWebUI`. It can be the `web` part of a plugin's zip file. Without a zip file, put its build output in `Plugins/<Name>/<Name>.dll` next to the website and restart it. Website plugins run with the same rights as the website, so only install ones you trust.

Every component that inherits `WidgetBase` and has `[Widget]` can be put on a dashboard:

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

Add `[ReadyWidget("Alpha votes", nameof(Site), "alpha")]` for a ready-made version with its settings filled in. Users see both in the list, under the plugin's name unless the widget sets a `Category`.

The dashboard draws the frame and builds the settings form from the `[WidgetSetting]` properties. To let users choose something other than a server, implement `IWidgetOptions`. Call `Refresh()` when there is something new to show, and use container units such as `cqw` to scale with the widget. `Tests/FakeWebPlugin` is a complete example.


## 🧠 Why Torch Web?

Managing Space Engineers servers traditionally requires manual setup, local access, and scattered tooling. Torch Web consolidates everything into a single, intuitive dashboard so you can:

- Reduce server downtime
- Monitor instances at a glance
- Automate common management tasks
- Scale your server environment with confidence


## 🛠️ Use Cases

- Community server hosting
- Dedicated Space Engineers server operators
- Multi-instance or multi-machine setups
- Remote server administration



## 📦 Project Goals

- Provide a **clean and reliable web UI** for Torch
- Maintain **strong typing and stability** across APIs
- Enable **real-time communication** between agents and the panel
- Keep deployment and configuration straightforward

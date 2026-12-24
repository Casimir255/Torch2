# Server settings

Open a server and choose **Settings**. The groups are on the left, and the search looks through names and descriptions. **Changed from default** lists what you changed.

![The settings of a server](images/server-settings.png)

Save when you're done. A running server uses most changes after a restart. The settings of a [world](Worlds#settings-of-a-world), such as the inventory size, are on the **Worlds** page.

## General

The name, the active world, the game port, the server's description and whether the game pauses while nobody plays. **Notes** are only for you and never shown to players.

## Starting and restarts

| Setting | What it does |
|---|---|
| **Start when the machine starts** | Starts the server together with its manager. |
| **Restart after a crash** | Also restarts it when the game stops responding for 3 minutes. |
| **Scheduled restarts** | After a number of minutes, or at times such as `04:00, 16:00`. The times are in the time zone of the server's machine. |

Players are warned in the chat before a scheduled restart. You choose how long before.

![Starting and restarts](images/settings-restarts.png)

After several crashes within a short time the server stays off, so that it doesn't restart forever. See [Troubleshooting](Troubleshooting#my-server-keeps-crashing).

## Players and access

- **Administrators**: one Steam ID per line. This makes them owners in the game.
- **Reserved players** can join even when the server is full.
- **Steam group ID**: only members of the group can join. Leave it empty for everyone.
- **Server password**: players need it to join.

A Steam ID is the 17 digit number of an account, not its name.

![Players and access](images/settings-access.png)

## Welcome message

A message for players who join, and a web page to open in their browser.

## Game updates

- **Update the game when the server starts**: on by default.
- **Steam branch**: `public` is the normal game. Servers on the same branch share one copy of it.
- **Restart when a game update is out**: leave it off when several servers share the game files. Those only update once all of them are stopped.

![Game updates](images/settings-updates.png)

## Chat

Spam protection, and whether chat is also written to the log.

## Advanced

- **Network address**: which address of the machine to listen on. `0.0.0.0` means all of them.
- **Add mods that other mods need**: on by default.
- **The game's own plugins**: not for Torch2 plugins. Those belong on the [Plugins](Plugins) page. Only people with **Manage plugin library** see this setting.

## Delete server

Removes the server and its files from the machine, including its worlds. Stop it first, and download the backups you want to keep.

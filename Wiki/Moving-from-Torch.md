# Moving from Torch

Torch2 can make a new server from your old Torch server. It copies the worlds, settings and plugins, and leaves the old folder as it is, so you can always go back.

> The import is an assistant. It can miss things, so check everything on the new server before you let players join. [What to check](#check-everything) has a list.

## Before you start

- Install Torch2 and connect the machine, as in [Installing](Installing).
- The old Torch folder has to be on a computer where Torch2's manager runs. If it isn't, see [From a rented server or another computer](#from-a-rented-server-or-another-computer).
- **Stop the old server.** Its world is only complete once it is off. Torch2 checks this before it copies.
- You need the [permissions](Roles-and-permissions) **Create servers** and **Manage plugin library**. Administrators have both.

## Import the server

1. On **Servers**, press **Import from Torch**.
2. Choose the machine and enter the folder with `Torch.Server.exe`, such as `C:\Torch`. A folder that holds several Torch servers works too. You then choose one of them.

   ![Choosing the old Torch folder](images/import-folder.png)

3. Look at what was found. Untick what you don't want, and change the name if you like.

   ![What was found in the old folder](images/import-overview.png)

4. Press **Import**. You can close the window while it copies.
5. Open the new server and [check everything](#check-everything). Then start it.

The new server stays off until you start it. If the old one was set to start with the machine, the new one starts with Torch2's manager from then on.

If the port is already used by another server in Torch2, it gets a free one, and the window tells you which.

> Don't run the old and the new server at the same time, not even for a test. Players would find two of them. Plugins of both would also use the same Discord bots, webhooks, databases and Nexus connections. To try the new one while the old one runs, first turn those off in the plugin settings on the new server's [Files](Files) page.

## What comes along

| | |
|---|---|
| **Worlds** | With their mods, world settings, factions and ranks |
| **Server settings** | Name, port, password, administrators, bans, reserved places, Steam group and welcome message |
| **Restarts** | Start with the machine, restart after a crash, and restart for game updates |
| **Plugins** | The ones that Torch used are ticked. They are added to the plugin library and to the server |
| **Plugin files** | Settings and data that plugins keep in the `Instance` folder, such as the ranks of Essentials |
| **From Torch itself** | Whitelist, chat name and Steam login token. These only work while the server has at least one Torch plugin |

Passwords and tokens are copied, but never shown.

## What doesn't

- The automatic saves that the game keeps in each world's `Backup` folder. Torch2 makes [its own backups](Backups).
- Folders in `Saves` without a `Sandbox.sbc`, because the game can't load those. The window names each one that isn't empty and says why.
- Logs, downloaded mods and Torch's windows. The game downloads the mods again.
- Extra DLLs that the game's own settings load. The window tells you when there are any.

## Check everything

Every old server is different, and the import only knows the usual places. Compare the new server with the old one:

- **Worlds:** the right world is chosen, and its [mods](Mods) and [world settings](Worlds) are the same.
- **Settings:** name, port, password, administrators, bans, reserved places and restarts, on the [Server settings](Server-settings) page.
- **Plugins:** each one is on the server's [Plugins](Plugins) page, loads without a problem, and has its settings.
- **Files:** anything that a plugin or mod kept outside of the `Instance` folder isn't copied. Upload it on the [Files](Files) page.
- **In the game:** join the server yourself, and look at your ships, factions, ranks and commands.

## Afterwards

- **Plugins:** they need the add-on **Old Torch plugins**. The import installs it if you may manage machines. Otherwise ask someone who may. Not every old plugin works, so read [Old Torch plugins](Old-Torch-plugins).
- **Paths:** paths to the old `Instance` folder in plugin settings are changed to the new server's folder. The window marks settings that name another place in the old Torch folder. Change those on the server's [Files](Files) page before the first start.
- **Whitelist:** without a Torch plugin on the server, the whitelist does nothing and everybody can join. Set a password or a Steam group instead.
- **Port:** if the server got another port, open it in your router and firewall.

Keep the old folder until you have played on the new server for a while.

## From a rented server or another computer

1. Stop the old server.
2. Copy its whole Torch folder to the computer with Torch2's manager, for example with your host's file manager or FTP. At least these have to be there:
   - `Torch.cfg`
   - the `Plugins` folder
   - the `Instance` folder. If `Torch.cfg` names another place under `InstancePath`, copy that folder as `Instance`.
3. Import the copy as above. You can delete it afterwards.

## When something goes wrong

| It says | What to do |
|---|---|
| This Torch server is running | Close Torch's window or stop its service, and press **Check again** |
| There is no Torch server in that folder | Enter the folder that has `Torch.cfg` or `Torch.Server.exe` in it |
| There is no folder where this Torch keeps its worlds | Copy the `Instance` folder next to `Torch.cfg` |
| There isn't enough space | Free some space on the drive with Torch2's servers, or untick worlds |
| A file changed while it was copied | Something still uses the old server. Stop it and import again |

An import that fails or is cancelled leaves no server behind.

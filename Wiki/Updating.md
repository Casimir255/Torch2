# Updating

Update the website and all managers together. When their versions don't fit, the website refuses the manager, and the manager's log says which one is older.

## Before you start

1. Stop your servers.
2. On **Website settings**, download a backup of the website.

## The website

1. Close it.
2. Unzip the new version over the old folder. Your settings are in `website.yml` and your data is in `Data`. The download contains neither.
3. Start it.

## A manager

1. Close it with Ctrl+C, or stop the service.
2. Unzip the new version over the old folder. Your servers are in `Data`, and the settings are in `manager.yml`. The Windows download includes the matching `Torch2.SE1` in `Hosts/SE1`.
3. Start it.

If a machine uses an [add-on](Old-Torch-plugins), open **Add-ons** in its menu afterwards. It offers an update when the manager came with a newer one.

## From version 1.0.1-beta1

Torch2 was called Ignite then, so the programs and some files have new names. Your servers, worlds, logins and links to machines stay as they are.

| Old name | New name |
|---|---|
| `IgniteWebUI.exe` | `Torch2.Web.exe` |
| `IgniteManager.exe` | `Torch2.Manager.exe` |
| `IgniteSE1.exe` | `Torch2.SE1.exe` |
| `IgniteWebUI.yml` | `website.yml` |
| `igniteCMDName` in `cfg.yml` | `windowName` |
| Variables with `IGNITE_` | `TORCH2_` |
| `ignite-<date>.log` | `torch2-<date>.log` |

1. Update the website and the managers as above, and start the programs with the new names. They take over the old settings files, and old variables keep working.
2. Update shortcuts, scripts and services that start the old programs. For a Windows service that is called `IgniteManager`, in a terminal opened as administrator:

   ```powershell
   sc.exe config IgniteManager binPath= "C:\Ignite\Torch2.Manager.exe"
   ```

   For Linux, change `ExecStart` in the unit.
3. If a machine uses the add-on for old Torch plugins, open **Add-ons** in its menu and update it. Servers with Torch plugins need that before they start.
4. When everything runs, delete the files with names that start with `Ignite` from the folders, and `ignite-*.log` when you don't need those logs any more. Don't start the old programs again.

Plugins for servers keep working. A plugin with a part for the website needs a new version from its author, because that part uses the old names. Plugin authors replace `IgniteWebUI` with `Torch2.Web` and `IgniteAPI` with `Torch2.API`, and build again.

## The game

With **Update the game when the server starts** on, each start gets the newest version. The update is skipped while another server is running from the same game files.

## From a version with profiles

The manager converts each server once:

- The profile that was in use becomes the server's settings.
- Every other profile becomes a stopped server of its own, with a copy of its world and a free port.
- The old profiles move to `Backups` in the server's data folder. No world is changed or removed.

# Updating

Update the website and all managers together. When their versions don't fit, the website refuses the manager, and the manager's log says which one is older.

## Before you start

1. Stop your servers.
2. On **Website settings**, download a backup of the website.

## The website

1. Close it.
2. Unzip the new version over the old folder. Your settings are in `IgniteWebUI.yml` and your data is in `Data`. The download contains neither.
3. Start it.

## A manager

1. Close it with Ctrl+C, or stop the service.
2. Unzip the new version over the old folder. Your servers are in `Data`, and the settings are in `manager.yml`. The Windows download includes the matching `IgniteSE1` in `Hosts/SE1`.
3. Start it.

If a machine uses an [add-on](Old-Torch-plugins), open **Add-ons** in its menu afterwards. It offers an update when the manager came with a newer one.

## The game

With **Update the game when the server starts** on, each start gets the newest version. The update is skipped while another server is running from the same game files.

## From a version with profiles

The manager converts each server once:

- The profile that was in use becomes the server's settings.
- Every other profile becomes a stopped server of its own, with a copy of its world and a free port.
- The old profiles move to `Backups` in the server's data folder. No world is changed or removed.

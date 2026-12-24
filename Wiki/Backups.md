# Backups

Torch2 backs up the active world while the server runs, and also before game updates and mod changes. You don't have to turn anything on.

![The backups of a server](images/backups.png)

## Go back to a backup

1. On the server's **Backups** page, press **Restore** next to the moment you want.
2. Choose whether to bring back the server's settings from then too.
3. Confirm.

The world as it is now is backed up first, so you can press **Undo**. Players online get a one minute warning, then the server restarts.

Some mods and plugins keep files for the whole server. They only go back when you tick that box, because the server's other worlds use them too.

![Going back to a backup](images/backup-restore.png)

## Other things you can do

In the menu of a backup:

- **Download** saves it as a zip file. The `World` folder in it is the whole world.
- **Open as a new world** adds a copy next to your current world, which isn't touched.
- **Keep forever** stops it from being cleaned up.

**Back up now** makes one at once.

![The menu of a backup](images/backup-menu.png)

## How long backups stay

| Choice | Automatic backups |
|---|---|
| **Light** | Every 3 hours for a day, then daily for 3 days |
| **Normal** (recommended) | Every hour for a day, daily for a week, weekly for a month |
| **Long** | Every hour for 2 days, daily for a month, weekly for 3 months |

**More options** sets how often they are made and the most disk space to use.

![How long backups stay](images/backup-options.png)

## Keep a second copy

The backups are on the same computer as the server. If its disk breaks, both are gone. Under **More options**, set a **Second backup folder** on another drive or computer, and every backup is copied there. A manager that runs as a Windows service needs permission for that folder. To set it, your [role](Roles-and-permissions) needs both **Delete backups** and **Download backups**.

If you lose the first folder, copy the zip files to `Backups/<server's id>` in the manager's data folder.

These backups are for worlds. The website has [its own](The-website#backup-of-the-website).

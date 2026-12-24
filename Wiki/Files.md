# Files

A server's **Files** page is for the settings files of mods and plugins. You can edit, download, upload, rename and delete there, without remote access to the machine.

![The files of a server](images/files.png)

The buttons at the top go straight to the usual places: mod settings of the world, mod settings of the whole server, plugin files, worlds and logs.

Choose a text file to edit it:

![Editing a file](images/file-editor.png)

## While the server is on

Many mods and plugins overwrite their files when the server stops. So the website asks:

- **Save at next start** is safest. The change waits until the server starts again.
- **Save now** changes the file at once, but the mod may overwrite it.

The files of the running world are locked until the server is off, apart from mod settings.

![Saving while the server is on](images/file-save.png)

## Undo

**Recent changes** lists what people changed on this page, with an **Undo** for each. It keeps the last 200 changes, up to 2 GB. Changes that mods, plugins or the game made aren't in it.

![Recent changes with undo](images/file-changes.png)

## Limits

- Uploads can be up to 500 MB per file.
- Programs and scripts can't be uploaded. Use the [Plugins](Plugins) page for plugins.
- Files that Torch2 manages itself aren't shown.

> Some of these files have passwords in them. Only people whose [role](Roles-and-permissions) has **Read files** can open them.

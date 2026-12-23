# Worlds

A server can have several worlds and runs one at a time.

![The worlds of a server](images/worlds.png)

| To | Do this |
|---|---|
| Make a world | **New world**, then pick a template and a name. |
| Switch worlds | **Use this world**. It loads at the next start. |
| Delete a world | **Delete**. It is backed up first, so you can bring it back from [Backups](Backups). The active world can't be deleted. |

The full list needs the server to be on. When it's off, choose **Open for setup** to change worlds without starting the game. You can change the settings of worlds either way.

![Making a new world](images/new-world.png)

To run two worlds at the same time, make a second server.

## Settings of a world

**Settings** next to a world shows everything the game lets you change, such as the number of players, the inventory size or the asteroid settings. The list comes from the installed game, so it fits its version.

![The settings of a world](images/world-settings.png)

- **Search** looks at names and descriptions.
- **Changed from default** shows what is different from a normal world.
- Changes count from the world's next start.

![Only the settings that were changed](images/world-settings-changed.png)

### Export, import and copy

- **Export** saves the settings as a file.
- **Import** reads such a file. It also takes the game's own `Sandbox_config.sbc`, `Sandbox.sbc` and `SpaceEngineers-Dedicated.cfg`.
- **Copy to other worlds** replaces their settings with these, on any server. Settings that shape the terrain, such as the asteroid seed, stay as they are.

![Copying settings to other worlds](images/world-settings-copy.png)

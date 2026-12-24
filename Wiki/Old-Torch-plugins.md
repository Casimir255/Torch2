# Old Torch plugins

Torch2 can run many plugins that were made for the old Torch, without changing them. This is an add-on that you install once on each machine.

To bring over a whole server with its worlds and plugins, see [Moving from Torch](Moving-from-Torch).

![The add-ons of a machine](images/add-ons.png)

## Turn it on

1. On **Machines**, open the three-dot menu of the machine and choose **Add-ons**.
2. Install **Old Torch plugins**.
3. Add the plugin's zip file on the **Plugins** page and choose it for a server, like [any other plugin](Plugins).
4. Restart the server.

If the add-on isn't there, you probably built the manager yourself. [LegacyTorch/README.md](https://github.com/Casimir255/Torch2/blob/main/LegacyTorch/README.md) says how to build it too.

## What was tested

| Plugin | Version | Result |
|---|---|---|
| Essentials | 1.7.7 | Its commands work in the game |
| Quantum Hangar | 3.2.73 | Saving and loading a ship works |
| Nexus | 3.03.26 | Loads. Not tested with a controller yet |

Other plugins may work, but haven't been tried. Test on a copy of your world first.

## Settings of an old plugin

These plugins had windows in the old Torch, which don't exist here. Change their settings files on the server's [Files](Files) page.

## Update or uninstall

Use the same **Add-ons** window. Servers that are using the add-on have to be stopped first, and the window lists them. After you uninstall it, servers start without the plugins that need it, or don't start when such a plugin is **Required**. Worlds, plugins and their settings stay.

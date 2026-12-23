# Plugins

A plugin adds features to a server. Players don't have to install anything.

> A plugin can do anything the server itself can do on its machine. Only add plugins from people you trust.

![The plugins of a server](images/plugins.png)

## Add a plugin

1. Open **Plugins** under **Across servers**, choose **Add plugin** and pick its zip file. It can be up to 100 MB.
2. Open a server's own **Plugins** page, choose **Add plugin** and pick it from the list.
3. Restart the server.

Plugins made for the old Torch need [one more step](Old-Torch-plugins).

![Choosing a plugin for a server](images/add-plugin.png)

## Set it up

**Open** shows the plugin's settings and pages. They are separate for each server. The settings appear after the server has started with the plugin once.

![The settings of a plugin](images/plugin-settings.png)

A plugin can also have pages of its own:

![A page of a plugin](images/plugin-page.png)

## Options

| Option | What it does |
|---|---|
| **Required** | The server doesn't start when the plugin can't be loaded. Otherwise it starts without the plugin, and the page shows why. |
| **Update automatically** | Uses every new version you add to the website, from the next start. |

To update by hand, add the new zip file, then press **Update** on the main Plugins page or on the server's.

![All plugins, with an update for one of them](images/plugin-library.png)

## Plugins with a part for the website

Some plugins also add pages or widgets to the website. That part is off until you choose **Turn on** and restart the website. It can do everything the website can, on every machine, so be extra careful with it.

## Remove a plugin

**Remove** is in the plugin's menu on the server's page. Its settings stay, in case you add it again.

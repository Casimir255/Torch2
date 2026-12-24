# Troubleshooting

## I can't find the setup code

It is in the website's window, and in the newest `webui` file in its `Logs` folder. With Docker, use `docker logs`. After a restart there is a new code, until the first account exists.

## The manager doesn't connect

- **The code doesn't work:** it works once, for 15 minutes. Get a new one with **Add machine**.
- **It refuses an address without encryption:** add `--allow-http` in a network you trust, or [set up HTTPS](The-website#secure-address-https).
- **It can't reach the website:** open the address in a browser on the manager's computer. `localhost` only works when both are on the same computer.
- **Different versions:** [update](Updating) the older one.
- **"Another manager is already using" its folder:** the manager is already running, maybe as a service.

The manager's own log is in the `Logs` folder next to it.

## Space Engineers isn't available on a machine

- The machine has to run Windows.
- The manager needs `Torch2.SE1.exe` in `Hosts/SE1`. It is in the Windows download. If you built the manager yourself, copy it there or change `sE1HostPath` in `manager.yml`.

## My server doesn't start

Open its **Console** page and choose **Warnings and errors**.

![Only warnings and errors](images/log-errors.png)

Common reasons:

- A plugin marked **Required** can't be loaded. The **Plugins** page shows why.
- Another server uses the same game port.
- The disk is full.

## My server keeps crashing

After a crash the manager waits a little longer before each restart. After several crashes close together it leaves the server off.

1. Look at the last errors on the **Console** page.
2. Remove the plugin or mod you added last. Removing a mod also removes what was built with it, so back up first.
3. [Restore a backup](Backups) from before the trouble began.

## Players can't join

- Check that the server says **Running**.
- Open the UDP game port in the firewall, and forward it in the router.
- Look for a server password, a Steam group or a full server in the [settings](Server-settings).

## Somebody can't see a server or a button

Their [roles](Roles-and-permissions) don't allow it. Check the server's **Access** tab, and use **View as** in their menu on the **Users** page to see what they see. Without **View server**, a server doesn't show at all.

## A server is stuck while stopping

Big worlds need time to save, so wait first. If it really is stuck, press **Force stop**. Everything since the last save is lost. If servers often need longer, raise **Time to shut down** in the [machine's settings](Machines-and-the-manager#settings-of-a-machine).

## My change to a settings file is gone

The mod or plugin overwrote it when the server stopped. Choose **Save at next start** on the [Files](Files) page.

## Ask for help

[Open an issue](https://github.com/Casimir255/Torch2/issues) with what you did, what happened, and the log of that day from **Files** on the **Logs** page. Logs can contain player names, Steam IDs and addresses. Check them before you post them.

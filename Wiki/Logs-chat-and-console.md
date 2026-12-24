# Logs, chat and console

## Logs

A server's **Console** page shows its log as it happens. **Logs** in the menu shows all servers together.

![The log of a server](images/logs.png)

![The logs of all servers](images/logs-all.png)

- Filter by level, such as **Warnings and errors**, by where a line comes from, or by text.
- **Keen** is the game itself. **Torch2** is the program around it.
- A long message shows its first line. Press the button next to it for the rest.
- **Files** has the log files of each day, to download. Your [role](Roles-and-permissions) decides which ones you see. For the website, only administrators get more than its own log.

![Only warnings and errors](images/log-errors.png)

The page only keeps the newest lines. **Website settings** changes how many. The files go further back: a server keeps 14 days, and the website normally 30.

![The log files of a server](images/log-files.png)

## Chat

A server's **Chat** page shows what players write. **Chat** in the menu shows all servers. You can only read there.

![The chat of a server](images/chat.png)

## Console commands

The box on the **Console** page runs a command on that server. `help` lists them all. The arrow keys bring back earlier commands. Some examples:

| Command | What it does |
|---|---|
| `players list` | Shows who is online |
| `players ban <player>` | Bans by Steam ID or name |
| `config worlds list` | Shows the worlds |

Commands of plugins work here without the `!` that they need in the game's chat.

### From a terminal

On the server's machine, `Torch2.SE1.exe` can send commands to a running server:

```powershell
.\Torch2.SE1 --servers
```

```powershell
.\Torch2.SE1 --server "My server" server status
```

```powershell
.\Torch2.SE1 --server "My server" --interactive
```

The first lists the running servers, the second runs one command, and the third lets you type commands until `exit`. If the manager is a Windows service, use a terminal opened as administrator.

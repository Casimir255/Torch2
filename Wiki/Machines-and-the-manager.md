# Machines and the manager

A machine is a computer that runs game servers. The manager runs on it and does the work.

![The machines page](images/machines.png)

Removing a machine on this page only ends its link with the website. Its servers keep running and their files stay.

## Settings of a machine

**Settings** next to a machine. Changes are used as soon as you save.

| Setting | What it does |
|---|---|
| **Machine name** | The name on the website. Empty uses the computer's name. |
| **Time to shut down** | How long a server gets to save and stop before it is force-closed, normally 2 minutes. Big worlds need more. |
| **Keep servers running when the manager closes** | For updating the manager without stopping the game. Stop the servers yourself before you turn off the computer. |
| **Warn when free disk space is below** | Normally 10 GB. 0 never warns. |

![The settings of a machine](images/machine-settings.png)

Other settings, such as folders, are only in `manager.yml` next to the manager. A wrong value there could cut the machine off, so the website doesn't change them.

## Commands in the manager's window

Type one and press Enter:

| Command | What it does |
|---|---|
| `status` | Shows the servers and what they are doing. |
| `stop` | Stops all servers safely, so worlds are saved. The manager keeps running. |
| `kill` | Ends all servers at once, without saving. Asks first, and only `yes` within 30 seconds does it. |
| `help` | Lists the commands. |

Ctrl+C closes the manager. It stops its servers safely first, unless they should keep running. Closing the window ends only the manager. Its servers keep running, and it finds them again when it starts.

A manager that runs as a service has no window, so it takes no commands.

## Other programs

A manager can also run programs that aren't Space Engineers. List them under `apps` in `manager.yml`, for example:

```yaml
apps:
- id: my-app
  name: My app
  executable: C:\MyApp\app.exe
  arguments:
  - --port
  - '{port}'
  stopCommand: quit
```

`{port}`, `{data}` and `{name}` are replaced with the server's own values. For safety, programs can only be added in this file, never from the website.

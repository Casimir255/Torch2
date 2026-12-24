# Roles and permissions

Roles decide what people can see and do on the website. They work like roles in Discord: you give people one or more roles, and a server can make exceptions.

![The permissions of a role](images/roles.png)

These roles are only for the website. A player's rank in the game is something else, and is on the [Players](Players) page.

## Give somebody access

1. On **Users**, choose **Add user** and enter a name and password.
2. Choose their roles in the window that opens. **Change roles** opens it again later.

![The users and their roles](images/users.png)

![Choosing the roles of a person](images/change-roles.png)

Changes count at once, also on pages that are already open. A window that is open on them closes, so unsaved changes in it are lost. Somebody without a role can sign in, but only sees a page that tells them to ask for one:

![What somebody without a role sees](images/no-role.png)

## The roles you start with

| Role | What it allows |
|---|---|
| **Administrator** | Everything, on every server |
| **Manager** | Everything on servers, except **Run console commands** and **Change files** |
| **Moderator** | What a Viewer can do, and kick, ban and unban players |
| **Viewer** | See servers, logs, chat and players |
| **Everyone** | Nothing at first. Every user has this role. |

You can change or delete them all, apart from **Everyone**, which always stays.

## Make your own role

1. On **Roles**, choose **Add role**, and give it a name and a colour.
2. Choose where it counts: on all servers, also new ones, or only on chosen servers. A role for chosen servers can't have permissions for the whole website.
3. Turn on what it allows, and save.

Somebody with several roles can do everything that any of them allows.

### The order of roles

Roles higher in the list are more powerful. People can only change roles and people below their own highest role, and can't give a permission they don't have. They also can't change a role or an exception in a way that takes something from people who aren't below them. The page then names the permission and the person. Administrators can do it.

## Exceptions on one server

A server's **Access** tab changes a role on that server only.

![The access tab of a server](images/server-access.png)

| Choice | What it means |
|---|---|
| Cross | Never on this server |
| Line | The same as the role |
| Check mark | Always on this server |

The page shows the result next to each permission, and where it comes from. **Clear exceptions** goes back to the role.

For example, let moderators restart only your event server: choose the check mark for **Start and stop** on that server's **Access** tab.

### When things disagree

1. The owner and administrators can do everything. Exceptions don't count for them.
2. For the others, the permissions of all their roles are added up.
3. Then the server's exceptions for **Everyone** count.
4. Then the exceptions for their own roles count. If those disagree with each other, **always** wins over **never**.

Without **View server**, nothing else counts on that server, and it doesn't show at all.

## Check it with View as

**View as this role** on the **Roles** page shows the website as somebody with that role sees it. **View as** in the menu of a user does it for that person. You can't change anything until you press **Stop**.

![The website as a role sees it](images/view-as-role.png)

## The owner

The first user is the owner. The owner can do everything, and nobody else can change or remove them. There is one owner. **Make owner** in the menu of a user hands it over, and the old owner becomes an administrator.

If the owner can't sign in anymore, run this on the website's computer, in the website's folder:

```powershell
.\IgniteWebUI set-owner <name>
```

Restart the website after that.

### After an update from an older version

The first user becomes the owner, and everyone else becomes an administrator. So nobody loses anything until you change their roles.

## History

**History** shows who did what in the last 90 days. A server's own **History** tab shows only that server. You can search for a person or for what they did.

- It has what people changed, and what they downloaded: backups, files, logs and world settings.
- It has every sign-in, and wrong passwords for names that exist. Wrong passwords show at most once every 5 minutes for each person.
- Of a console command it only keeps the name, because the rest can be a password.
- When a machine didn't answer, the entry says that nobody knows if it worked.
- What the website does by itself, such as scheduled restarts, isn't in it.

![The history](images/history.png)

## All permissions

### General

| Permission | What it allows | Be careful |
|---|---|---|
| **View server** | See the server, its state, worlds, mods, plugins and performance |  |
| **Start and stop** | Start, stop, restart, and open for setup |  |
| **Force stop** | End a stuck server without saving | Can lose progress |
| **Change server settings** | Name, notes, restart times and the game's settings. The game's own plugins also need Manage plugin library, and the world needs Manage worlds | Includes who is an admin in the game |
| **Change the dashboard** | Move, add and remove the widgets everyone sees |  |
| **View history** | See who did what on this server |  |
| **Delete server** | Its backups only go too with Delete backups | Can't be undone |

### Logs and chat

| Permission | What it allows | Be careful |
|---|---|---|
| **Read logs** | The live log and the server's log files |  |
| **Run console commands** | Type any command on the server | Almost full control of the server |
| **Read chat** | The game's chat |  |

### Players

| Permission | What it allows | Be careful |
|---|---|---|
| **View players** | Who is or was on the server, and who is banned |  |
| **Kick players** | Disconnect a player |  |
| **Ban and unban** | Keep a player out, or let them back in |  |
| **Change ranks** | Give a player a rank in the game | Can make game admins |

### Worlds

| Permission | What it allows | Be careful |
|---|---|---|
| **Change world settings** | Edit, import and copy the settings of a world |  |
| **Manage worlds** | Create, choose and delete worlds | Can delete a world |
| **Choose mods** | Pick and update the mod list of a world | Can't be undone in a saved world |

### Backups

| Permission | What it allows | Be careful |
|---|---|---|
| **Make backups** | Make a backup now, and mark one to keep |  |
| **Restore backups** | Go back to a backup, or open it as a new world | Replaces the world |
| **Download backups** | Save a backup as a zip file, and with Delete backups choose the second folder | The whole world leaves the machine |
| **Delete backups** | Delete backups and change how many are kept. The second backup folder also needs Download backups | Can't be undone |

### Files

| Permission | What it allows | Be careful |
|---|---|---|
| **Read files** | Open and download the server's files | Some hold passwords |
| **Change files** | Edit, upload, rename, delete and undo | Almost full control of the server |

### Plugins

| Permission | What it allows | Be careful |
|---|---|---|
| **Choose plugins** | Add, update and remove plugins from the website's list |  |
| **Change plugin settings** | See and edit the settings of each plugin |  |
| **Use plugin pages** | Open the pages of plugins. A plugin can have permissions of its own instead |  |

### Whole website

These don't belong to one server, so servers can't make exceptions for them.

| Permission | What it allows | Be careful |
|---|---|---|
| **Administrator** | Everything, on every server, now and after updates | Full control |
| **Create servers** | Add a new server on any machine |  |
| **Manage mod lists** | Create, edit, merge and delete the shared lists |  |
| **Manage plugin library** | Upload plugins, add one from a folder, change the game's own ones, and turn on website parts | Full control, because plugins are programs |
| **View machines** | Machines, their performance, and the logs of managers and the website |  |
| **Manage machines** | Add and remove machines, their settings and add-ons | Can cut off all their servers, or connect a machine that isn't yours |
| **Manage users** | Add and remove people, set new passwords, sign people out | Only people below them |
| **Manage roles** | Edit and give roles, and make exceptions on servers | Only roles below theirs, and they can't take anything from people above them |
| **Website settings** | Name, colours, home page, time to stay signed in, logs and HTTPS | Can make the website unreachable |
| **Website backups** | Download a copy of the website's data | Full control, because it has everyone's scrambled passwords |

### Permissions of plugins

A plugin can bring its own permissions. They are in a group called **Plugin:** and the plugin's name, on the **Roles** page and on the **Access** tabs. Only administrators have them until you turn them on for a role.

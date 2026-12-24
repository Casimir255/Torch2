namespace IgniteWebUI.Services.Accounts;

/// <summary>Something a role can allow.</summary>
/// <param name="Id">Stored in the database, so it never changes. <see cref="PermissionCatalog"/> says how a plugin's permission looks.</param>
/// <param name="Careful">Why somebody should think twice before they allow it, or nothing.</param>
/// <param name="OnServers">True when it is about one server, and servers can make exceptions. False for the whole website.</param>
public sealed record Permission(string Id, string Group, string Name, string Description = "", string Careful = "", bool OnServers = true);

/// <summary>Torch2's own permissions. Plugins add theirs in <see cref="PermissionCatalog"/>.</summary>
public static class Permissions
{
    public const string ViewServer = "server.view";
    public const string StartStop = "server.power";
    public const string ForceStop = "server.kill";
    public const string ChangeSettings = "server.settings";
    public const string ChangeDashboard = "server.dashboard";
    public const string DeleteServer = "server.delete";
    public const string ViewHistory = "server.history";
    public const string ReadLogs = "logs.read";
    public const string RunCommands = "console.run";
    public const string ReadChat = "chat.read";
    public const string ViewPlayers = "players.view";
    public const string KickPlayers = "players.kick";
    public const string BanPlayers = "players.ban";
    public const string ChangeRanks = "players.rank";
    public const string ChangeWorldSettings = "worlds.settings";
    public const string ManageWorlds = "worlds.manage";
    public const string ChooseMods = "worlds.mods";
    public const string MakeBackups = "backups.make";
    public const string RestoreBackups = "backups.restore";
    public const string DownloadBackups = "backups.download";
    public const string DeleteBackups = "backups.delete";
    public const string ReadFiles = "files.read";
    public const string ChangeFiles = "files.change";
    public const string ChoosePlugins = "plugins.choose";
    public const string ChangePluginSettings = "plugins.settings";
    public const string UsePluginPages = "plugins.pages";

    public const string Administrator = "administrator";
    public const string CreateServers = "servers.create";
    public const string ManageModLists = "modlists.manage";
    public const string ManagePlugins = "library.manage";
    public const string ViewMachines = "machines.view";
    public const string ManageMachines = "machines.manage";
    public const string ManageUsers = "users.manage";
    public const string ManageRoles = "roles.manage";
    public const string WebsiteSettings = "website.settings";
    public const string WebsiteBackups = "website.backups";

    public const string WebsiteGroup = "Whole website";

    /// <summary>In the order of the pages.</summary>
    public static IReadOnlyList<Permission> All { get; } =
    [
        new(ViewServer, "General", "View server", "See the server, its state, worlds, mods, plugins and performance"),
        new(StartStop, "General", "Start and stop", "Start, stop, restart, and open for setup"),
        new(ForceStop, "General", "Force stop", "End a stuck server without saving", "Can lose progress"),
        new(ChangeSettings, "General", "Change server settings", "Name, notes, restart times and the game's settings. The game's own plugins also need Manage plugin library, and the world needs Manage worlds", "Includes who is an admin in the game"),
        new(ChangeDashboard, "General", "Change the dashboard", "Move, add and remove the widgets everyone sees"),
        new(ViewHistory, "General", "View history", "See who did what on this server"),
        new(DeleteServer, "General", "Delete server", "Its backups only go too with Delete backups", "Can't be undone"),

        new(ReadLogs, "Logs and chat", "Read logs", "The live log and the server's log files"),
        new(RunCommands, "Logs and chat", "Run console commands", "Type any command on the server", "Almost full control of the server"),
        new(ReadChat, "Logs and chat", "Read chat", "The game's chat"),

        new(ViewPlayers, "Players", "View players", "Who is or was on the server, and who is banned"),
        new(KickPlayers, "Players", "Kick players", "Disconnect a player"),
        new(BanPlayers, "Players", "Ban and unban", "Keep a player out, or let them back in"),
        new(ChangeRanks, "Players", "Change ranks", "Give a player a rank in the game", "Can make game admins"),

        new(ChangeWorldSettings, "Worlds", "Change world settings", "Edit, import and copy the settings of a world"),
        new(ManageWorlds, "Worlds", "Manage worlds", "Create, choose and delete worlds", "Can delete a world"),
        new(ChooseMods, "Worlds", "Choose mods", "Pick and update the mod list of a world", "Can't be undone in a saved world"),

        new(MakeBackups, "Backups", "Make backups", "Make a backup now, and mark one to keep"),
        new(RestoreBackups, "Backups", "Restore backups", "Go back to a backup, or open it as a new world", "Replaces the world"),
        new(DownloadBackups, "Backups", "Download backups", "Save a backup as a zip file, and with Delete backups choose the second folder", "The whole world leaves the machine"),
        new(DeleteBackups, "Backups", "Delete backups", "Delete backups and change how many are kept. The second backup folder also needs Download backups", "Can't be undone"),

        new(ReadFiles, "Files", "Read files", "Open and download the server's files", "Some hold passwords"),
        new(ChangeFiles, "Files", "Change files", "Edit, upload, rename, delete and undo", "Almost full control of the server"),

        new(ChoosePlugins, "Plugins", "Choose plugins", "Add, update and remove plugins from the website's list"),
        new(ChangePluginSettings, "Plugins", "Change plugin settings", "See and edit the settings of each plugin"),
        new(UsePluginPages, "Plugins", "Use plugin pages", "Open the pages of plugins. A plugin can have permissions of its own instead"),

        new(Administrator, WebsiteGroup, "Administrator", "Everything, on every server, now and after updates", "Full control", OnServers: false),
        new(CreateServers, WebsiteGroup, "Create servers", "Add a new server on any machine", OnServers: false),
        new(ManageModLists, WebsiteGroup, "Manage mod lists", "Create, edit, merge and delete the shared lists", OnServers: false),
        new(ManagePlugins, WebsiteGroup, "Manage plugin library", "Upload plugins, add one from a folder, change the game's own ones, and turn on website parts", "Full control, because plugins are programs", OnServers: false),
        new(ViewMachines, WebsiteGroup, "View machines", "Machines, their performance, and the logs of managers and the website", OnServers: false),
        new(ManageMachines, WebsiteGroup, "Manage machines", "Add and remove machines, their settings and add-ons", "Can cut off all their servers, or connect a machine that isn't yours", OnServers: false),
        new(ManageUsers, WebsiteGroup, "Manage users", "Add and remove people, set new passwords, sign people out", "Only people below them", OnServers: false),
        new(ManageRoles, WebsiteGroup, "Manage roles", "Edit and give roles, and make exceptions on servers", "Only roles below theirs, and they can't take anything from people above them", OnServers: false),
        new(WebsiteSettings, WebsiteGroup, "Website settings", "Name, colours, home page, time to stay signed in, logs and HTTPS", "Can make the website unreachable", OnServers: false),
        new(WebsiteBackups, WebsiteGroup, "Website backups", "Download a copy of the website's data", "Full control, because it has everyone's scrambled passwords", OnServers: false)
    ];

    private static readonly HashSet<string> Website = [.. All.Where(p => !p.OnServers).Select(p => p.Id)];

    /// <summary>Everything that isn't known to be about the whole website is about servers, such as a plugin's permissions.</summary>
    public static bool IsOnServers(string permission) => !Website.Contains(permission);
}

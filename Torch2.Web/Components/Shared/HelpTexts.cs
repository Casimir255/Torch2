using Torch2.API.Models;

namespace Torch2.Web.Components.Shared;

/// <summary>
/// The explanations behind the info buttons, together in one place so that the same thing is explained the same way
/// everywhere. Each line is a paragraph. Change them together with what they describe.
/// </summary>
public static class HelpTexts
{
    // Words

    public const string SimSpeed =
        "How fast the game runs. 1.00 is full speed. At 0.50 everything in the world takes twice as long.\n" +
        "It drops when the server can't keep up, usually because of many or very large ships and stations, or heavy mods and scripts.";

    public const string Grids =
        "Everything built from blocks is a grid: ships, stations and rovers. Ones that are attached to each other, for example with a rotor or a connector, count as one.\n" +
        "More and larger grids are more work for the server.";

    public const string LoadOrder =
        "The game loads the mods from top to bottom. When two mods change the same thing, the lower one wins.\n" +
        "Only change the order when a mod's page asks for it, or when two mods get in each other's way.";

    // Every server page

    public static string Status(ServerStatusEnum status) => status switch
    {
        ServerStatusEnum.Offline =>
            "The machine of this server isn't connected to the website, so nothing is known about the server and it can't be changed here. The server itself may still be running.\n" +
            "Check that the computer is on, and that the Torch2 Manager runs on it.",
        ServerStatusEnum.Installing =>
            "The machine is getting the game's files or mods. The first time that is a download of several gigabytes. The server starts by itself when it is done.\n" +
            "Stop cancels the start.",
        ServerStatusEnum.Initializing or ServerStatusEnum.Starting =>
            "The server is starting. Large worlds and many mods make this take longer. The Console page shows what it is doing.",
        ServerStatusEnum.Running =>
            "Restart and Stop save the world first. Both begin at once and disconnect everyone, without a warning in the game. If somebody is playing, the website asks you first.\n" +
            "A restart also updates the game, when that is on in the server's settings, and uses the settings, mods and plugins you changed.",
        ServerStatusEnum.Stopping =>
            "The server is saving its world and closing. That can take a few minutes.\n" +
            "Force stop is only for a server that is stuck. It closes the server without saving, so everything since the last save is lost.",
        ServerStatusEnum.Idle =>
            "The server's program is open, but the game isn't running, so nobody can join. You can make and choose worlds now.\n" +
            "Press Start to run the game, or Stop to close it again.",
        ServerStatusEnum.Error =>
            "The server couldn't start, or it stopped by itself. The Console page usually shows why, in its last lines.\n" +
            "Press Start to try again. If its world is damaged, go back to an earlier one on the Backups page.",
        _ =>
            "Start checks for a game update, when that is on in the server's settings, and then loads the chosen world.\n" +
            "Open for setup starts only the server's program, without the game. Use it to make a new world before anybody can join."
    };

    // Pages of one server

    public const string Worlds =
        "A server can keep several worlds, but it runs one at a time. \"Use this world\" chooses the one for the next start. The running world goes on until you restart.\n" +
        "Deleting a world makes a backup first. The world in use can't be deleted, so choose another one before that.";

    public const string WorldMods =
        "A world gets its mods from a mod list. You make those on the Mod lists page, and can use the same one for many worlds.\n" +
        "Changes load at the server's next start. When a mod is removed, everything built with it disappears from the world.";

    public const string WorldSettings =
        "These belong to this one world. When its server is running, changes are used after a restart.\n" +
        "Import reads the settings from a file, and changes nothing until you save. Export saves them as a file. Copy gives other worlds the same settings. Export and Copy use what is saved, so save your changes first.";

    public const string Backups =
        "A backup is a copy of a world at one moment. They are made automatically while the server runs, unless you turn that off below, and always before a world is deleted.\n" +
        "Restore puts the world back. The world as it is now is backed up first, so you can undo it.\n" +
        "In the menu of a backup, \"Open as a new world\" adds it as another world and leaves the current one alone. \"Keep forever\" means it is never cleaned up.";

    public const string SecondBackupFolder =
        "Protects you when the drive with the servers breaks. The folder is on the server's machine, or one that machine can reach, such as D:\\Backups or \\\\nas\\backups.\n" +
        "If it can't be reached, the backups on the machine itself still work, and this page tells you.";

    public const string BackupBeforeUpdates =
        "Game updates sometimes break a world. With this on, you can go back to how it was just before the update.\n" +
        "If this backup doesn't work, the server starts without updating the game.";

    public const string BackupBeforeModChanges =
        "Removing a mod also removes everything built with it, and that can't be undone in the world itself. With this on, there is a backup from just before.";

    public const string Players =
        "Use the menu behind a player to kick or ban them, or to change their rank.\n" +
        "Someone who is kicked can come back after 5 minutes. Someone who is banned can't, until you unban them. A rank belongs to this world, and admins can do almost everything in the game.";

    public const string ServerPlugins =
        "Plugins add features to the server itself. Players don't have to download anything for them. Mods change the game, and belong to a world.\n" +
        "Add a plugin to the website first, on the Plugins page in the menu. Then choose it here. Adding, updating and removing count from the server's next start.";

    public const string RequiredPlugin =
        "What happens when this plugin can't be loaded. On: the server doesn't start, and says why. Off: it starts without the plugin.\n" +
        "Turn it on for plugins your players shouldn't be without, such as one that protects the server.";

    public const string UpdatePlugin =
        "The server switches to every new version that is added to this website, from its next start. The website doesn't look for new versions on the internet.";

    public const string Performance =
        "The machine measures this every 10 seconds, also while the website is closed, and keeps it for 30 days. In the graphs, the line is the average and the light area goes up to the highest value.";

    public const string Processor =
        "The share of the whole machine's processor, with all its cores together.\n" +
        "The game does a lot of its work on a single core, so a server can be slow while this number is low. Sim speed tells you whether it is.";

    public const string ServerSettings =
        "These belong to the server, whichever world it runs. How the game plays, such as speeds and limits, is in the settings of each world, on the Worlds page.\n" +
        "Nothing changes until you save. \"Changed from default\" lists what is different from a new server, and \"Use the default\" puts a setting back.";

    public const string Files =
        "Mods and plugins keep their own settings in files, and you can change those here. The buttons below the title go to the usual places. Settings of the server and the world have their own pages.\n" +
        "Most mods and plugins only read their files when they start, so restart the server after a change.\n" +
        "Made a mistake? Recent changes can undo it. It remembers up to 200 changes, fewer when the files are very large.";

    // Logs and chat

    public const string Log =
        "Everything the server reports. Keen is the game itself, and Torch2 is the program around it. \"Warnings and errors\" is the best place to start when something is wrong.\n" +
        "Pause and Clear only change what you see here. Files has the complete logs, to download.";

    public const string Chat =
        "What players write in the game. You can only read it here.\n" +
        "Pause and Clear only change what you see here.";

    public const string Commands =
        "Type help to see every command. The up arrow brings back what you typed before.";

    // Pages of the website

    public const string Servers =
        "A server runs one Space Engineers world that players can join, on one of your machines.\n" +
        "Restart and Stop save the world first, and disconnect everyone.\n" +
        "Sim speed is how fast the game runs. 1.00 is full speed. It turns yellow below 0.90 and red below 0.60.";

    public const string Dashboard =
        "Everyone who uses this website sees the same dashboard. Press Edit to add, move or remove widgets. Nothing changes until you save.";

    public const string ModLists =
        "Mods change the game: new blocks, weapons or rules. Players get them by themselves when they join.\n" +
        "Changing a list doesn't change any world yet. A world gets the changes when you press Update on the list's page, and loads them at its server's next start.";

    public const string UsedBy =
        "The worlds that got their mods from this list. After you change the list, Update sends the changes to them, and they load at each server's next start.";

    public const string Plugins =
        "Plugins add features to the server itself, such as commands or protection. Players don't have to download anything for them.\n" +
        "Adding a plugin here only puts it on the website. After that, choose it on the Plugins page of each server that should use it.\n" +
        "A plugin can do anything the server can do on its machine, so only add ones you trust.";

    public const string WebPart =
        "This plugin comes with its own pages or widgets for this website. They can do anything the website can do, so they stay off until you turn them on.\n" +
        "Turning it on or off counts from the website's next start. The plugin works on servers either way.";

    public const string AllPlayers =
        "The website remembers this by itself, so players also show while their server is off. A player who was on several servers has one line, with the servers under it.\n" +
        "To kick, ban or change the rank of a player, go to the Players page of the server.";

    public const string Machines =
        "A machine is a computer that runs your game servers. The Torch2 Manager is the program on it that installs, starts and watches them. One machine can run several servers.\n" +
        "In a machine's menu, Remove only takes it off this website. Its servers keep running, and their files stay.";

    public const string OfflineMachine =
        "The website can't reach the Torch2 Manager on this computer. Its servers may still be running.\n" +
        "Check that the computer is on and has a network connection, and that Torch2.Manager.exe runs on it. It connects again by itself.";

    public const string Users =
        "Somebody without a role sees almost nothing. Give them one with Change roles. View as shows the website the way they see it.\n" +
        "You can only change people below you, so nobody can take rights from the ones who gave them. The owner is above everyone.\n" +
        "A new password signs that user out everywhere.";

    public const string Roles =
        "Roles work like in Discord. The ones higher in the list are more powerful: people can only change roles and people below their own highest role, and can't give what they don't have.\n" +
        "Everyone is the role that everybody has. To make a difference on one server, use the Access tab of that server.";
    public const string Access =
        "Each line first follows the role. The cross means never on this server, and the check mark means always on this server.\n" +
        "When somebody has several roles with different exceptions, always wins over never. Exceptions of other roles win over those of Everyone.\n" +
        "Without View server, nothing else counts, and the server doesn't show at all.";
    public const string Certificate =
        "A certificate proves to browsers that this website is really yours, so that the connection can be encrypted. You get one for a domain name you own, for example for free from Let's Encrypt.\n" +
        "You don't need this when you only use the website on its own computer. When you open it to the internet, you do.";
}

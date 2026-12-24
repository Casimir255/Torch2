using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using Torch2.API.DTOs.Chat;
using Torch2.API.DTOs.Instances;
using Torch2.API.DTOs.Logs;
using Torch2.API.Games;
using Torch2.API.Imports;
using Torch2.API.Machines;
using Torch2.API.Models;
using Torch2.API.Models.Configs;
using Torch2.API.Plugins;
using Torch2.Manager.Configs;
using Torch2.Manager.Games.SE1;
using Microsoft.AspNetCore.SignalR.Client;

namespace Screenshots;

/// <summary>The machines, servers, players and everything else on the pictures. All of it is made up.</summary>
internal static class MadeUp
{
    public const string Main = "00000000-0000-0000-0000-00000000a001";

    private const long GB = 1L << 30;
    private const long MB = 1L << 20;

    public static readonly DateTime Now = DateTime.UtcNow;

    public sealed record Server(string Id, string Name, int Port, string World, ServerState State, double Hours, int Players, int MaxPlayers, float SimSpeed, uint Grids, double Cpu, double Memory);

    public static readonly Server[] Nova =
    [
        new(Main, "Frontier Survival", 27016, "Star System", ServerState.Running, 31, 14, 24, 0.99f, 412, 21, 9.4),
        new("00000000-0000-0000-0000-00000000a002", "Red Planet", 27017, "Mars Colony", ServerState.Running, 6.5, 6, 16, 1f, 187, 12, 6.1),
        new("00000000-0000-0000-0000-00000000a003", "Creative Yard", 27018, "Shipyard", ServerState.Stopped, 52, 0, 0, 0, 0, 0, 0)
    ];

    public static readonly Server[] Orion =
    [
        new("00000000-0000-0000-0000-00000000b001", "Moon Miners", 27016, "Moon Base", ServerState.Running, 12, 9, 20, 0.94f, 263, 28, 7.2)
    ];

    private static readonly string[] Names =
        ["Moonpie", "RustyDrill", "Captain Bolt", "Nyx", "Gravel", "Sparks", "Juniper", "Oxygen Low", "Tinfoil", "Halvard", "Pixel", "Cobalt", "Dusty", "Marrow", "Wren", "Thruster", "Biscuit", "Echo Nine"];

    public static GameDescriptor Game()
    {
        // The real description, so that the pictures have the real settings.
        var game = new SE1GameModule(new ManagerConfig(), null!, null!, null!).Descriptor;
        game.IsAvailable = true;
        game.UnavailableReason = null;
        game.Imports = [new() { Id = "torch", Name = "Torch", FolderHint = "The one with Torch.Server.exe, or a folder with several of those" }];
        return game;
    }

    public static ServerSnapshot Snapshot(Server server) => new()
    {
        Id = server.Id, GameId = "se1", Name = server.Name, Port = server.Port, World = server.World, State = server.State,
        StateSince = Now.AddHours(-server.Hours), AutoStart = true, RestartOnCrash = true, Plugins = [.. Plugins(server).Select(p => p.Choice)]
    };

    public static TorchInstanceBase Status(Server server) => new()
    {
        InstanceID = server.Id, TargetWorld = server.World, ServerStatus = ServerStatusEnum.Running, TorchVersion = "1.0.0",
        SimSpeed = server.SimSpeed, PlayersOnline = (ushort)server.Players, MaxPlayers = (ushort)server.MaxPlayers,
        TotalGrids = server.Grids, GameUpTime = TimeSpan.FromHours(server.Hours)
    };

    /// <summary>What servers tell the website without being asked.</summary>
    public static async Task ReportAsync(HubConnection connection, IEnumerable<Server> servers)
    {
        foreach (var server in servers)
        {
            List<ServerEvent> events = [Event(server, ServerEvents.LogHistory, Log(server)), Event(server, ServerEvents.Worlds, Worlds(server)), Event(server, ServerEvents.WorldTemplates, WorldTemplates()), Event(server, ServerEvents.Backups, Backups(server))];
            if (server.State == ServerState.Running)
            {
                events.Add(Event(server, ServerEvents.Status, Status(server)));
                events.AddRange(Chat().Select(message => Event(server, ServerEvents.Chat, message)));
            }

            await connection.InvokeAsync(MachineProtocol.ReportEvents, events);
        }
    }

    private static ServerEvent Event<T>(Server server, string name, T payload) =>
        new() { ServerId = server.Id, Name = name, Payload = JsonSerializer.SerializeToElement(payload, MachineProtocol.JsonOptions) };

    public static OperationResult Answer(OperationRequest request, bool isNova)
    {
        var server = Nova.Concat(Orion).FirstOrDefault(s => s.Id == request.ServerId);
        return request.Operation switch
        {
            MachineOperations.GetSettings => OperationResult.Ok(Settings(server!)),
            MachineOperations.GetWorlds => OperationResult.Ok(Worlds(server!).Select(w => w.Name).ToList()),
            MachineOperations.GetWorldSettings => OperationResult.Ok(WorldSettings(server!)),
            MachineOperations.GetPlayers => OperationResult.Ok(new PlayerList { Players = Players(server!) }),
            MachineOperations.GetMods => OperationResult.Ok(Mods(server!)),
            MachineOperations.GetPlugins => OperationResult.Ok(Plugins(server!)),
            MachineOperations.GetBackups => OperationResult.Ok(Backups(server!)),
            MachineOperations.GetPerformance => OperationResult.Ok(Performance(server, isNova ? Nova : Orion)),
            MachineOperations.GetAddOns => OperationResult.Ok(AddOns()),
            MachineOperations.GetMachineSettings => OperationResult.Ok(new MachineSettings { Name = isNova ? "Nova" : "Orion", ComputerName = isNova ? "NOVA" : "ORION" }),
            MachineOperations.ListFiles => OperationResult.Ok(Files()),
            MachineOperations.OpenFile => OperationResult.Ok(new FileText { Path = TextFile, Text = Text, Stamp = "1", IsServerOn = true }),
            MachineOperations.GetFileChanges => OperationResult.Ok(FileChanges()),
            MachineOperations.GetLogFiles => OperationResult.Ok(LogFiles()),
            MachineOperations.GetPluginSettings => OperationResult.Ok(PluginSettings()),
            MachineOperations.OpenPluginPage => OperationResult.Ok(PluginPage()),
            MachineOperations.InvokeFeature => OperationResult.Ok("Done"),
            ImportOperations.Look => OperationResult.Ok(new ImportLook { Preview = Import() }),
            _ => Unknown(request.Operation)
        };
    }

    private static ServerConfiguration Settings(Server server) => new()
    {
        Name = server.Name, AutoStart = true, Notes = "Ask in the staff channel before you change the world.",
        Restarts = new() { Times = ["04:00", "16:00"] },
        Settings =
        {
            ["world"] = SettingValues.ToElement(server.World),
            ["port"] = SettingValues.ToElement(server.Port),
            ["ServerDescription"] = SettingValues.ToElement("Friendly survival. New players welcome!"),
            ["PauseGameWhenEmpty"] = SettingValues.ToElement(true)
        },
        Options = { ["world"] = [.. Worlds(server).Select(w => w.Name)] }
    };

    private static WorldSettings WorldSettings(Server server)
    {
        var fields = JsonSerializer.Deserialize<List<SettingField>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "world-settings.json")), MachineProtocol.JsonOptions)!;
        var changed = new Dictionary<string, JsonElement>
        {
            ["GameMode"] = SettingValues.ToElement("Survival"),
            ["InventorySizeMultiplier"] = SettingValues.ToElement(5),
            ["BlocksInventorySizeMultiplier"] = SettingValues.ToElement(3),
            ["MaxPlayers"] = SettingValues.ToElement(server.MaxPlayers)
        };
        return new WorldSettings { World = server.World, Fields = fields, Values = changed };
    }

    private static List<WorldInfo> WorldTemplates() =>
    [
        new() { Name = "Star System", Description = "Planets, moons and asteroids to explore.", HasPlanets = true },
        new() { Name = "Empty World", Description = "Nothing but space." },
        new() { Name = "Asteroids", Description = "Space with asteroids to mine." },
        new() { Name = "Lone Survivor", Description = "Start alone on a planet.", HasPlanets = true }
    ];

    private static List<WorldInfo> Worlds(Server server)
    {
        WorldInfo World(string name, int created, double changed, double size) => new()
        {
            Name = name, CreatedUtc = Now.AddDays(-created), LastUpdatedUtc = Now.AddHours(-changed), SizeBytes = (long)(size * MB)
        };
        return server.Id == Main
            ? [World(server.World, 64, 0.1, 812), World("Event Arena", 20, 210, 96), World("Season One", 190, 1540, 640)]
            : [World(server.World, 40, 0.1, 320)];
    }

    private static List<WorldMods> Mods(Server server) =>
    [
        .. Worlds(server).Select((world, i) => new WorldMods
        {
            World = world.Name, IsActive = i == 0, Installed = i == 2 ? [] : ModReferences,
            ModListId = i == 2 ? null : 1, ModListName = i == 2 ? "" : ModListName, Chosen = i == 2 ? null : ModReferences
        })
    ];

    public const string ModListName = "Survival basics";

    public static readonly (string Name, double Megabytes, int DaysOld)[] ModDetails =
    [
        ("Sturdy Conveyors", 14.2, 12), ("Better Ore Scanner", 3.1, 30), ("Paint Shop", 0.4, 95), ("Cargo Labels", 1.8, 8),
        ("Night Lights", 22.6, 51), ("Quiet Thrusters", 6.3, 140), ("Door Closer", 0.1, 77)
    ];

    // Too short to be an item on Steam's workshop.
    private static readonly List<ModReference> ModReferences = [.. ModDetails.Select((mod, i) => new ModReference { Id = ModId(i), Name = mod.Name })];

    public static string ModId(int index) => $"{1001 + index}";

    private static List<ServerPlayer> Players(Server server)
    {
        var ranks = new[] { "Owner", "Admin", "Moderator" };
        string[] factions = ["[SUN] Sunward", "[IRN] Ironworks", "[DRF] Drifters"];
        var online = Names.Skip(server.Id == Main ? 0 : server.Port % 7).Take(server.Players).ToList();
        return
        [
            .. Names.Select((name, i) => new ServerPlayer
            {
                Id = $"765611900000{i + 1:00000}", Name = name, IsOnline = online.Contains(name), IsBanned = name == "Echo Nine",
                Rank = i < ranks.Length ? ranks[i] : "Player",
                SinceUtc = online.Contains(name) ? Now.AddMinutes(-(17 + i * 23 % 190)) : Now.AddDays(-(1 + i % 5)),
                Details = i % 4 == 3 ? [] : new() { ["Faction"] = factions[i % factions.Length] },
                Actions = name == "Echo Nine" ? ["unban"] : online.Contains(name) ? ["rank", "kick", "ban"] : ["rank", "ban"]
            })
        ];
    }

    private static List<PluginStatus> Plugins(Server server) =>
    [
        new()
        {
            Choice = new() { Id = "welcome", Name = "Welcome", Version = "1.0.0", AutoUpdate = true }, State = PluginState.Loaded, LoadedVersion = "1.0.0",
            IsKnown = true, HasSettings = true, Pages = [new() { Id = "visits", Title = "Visits" }]
        },
        new()
        {
            Choice = new() { Id = "daily-rewards", Name = "Daily Rewards", Version = "2.3.1", Required = true }, State = PluginState.Loaded, LoadedVersion = "2.3.1",
            IsKnown = true, HasSettings = true
        },
        new() { Choice = new() { Id = "ship-market", Name = "Ship Market", Version = "0.9.0" }, IsKnown = true }
    ];

    private static BackupStatus Backups(Server server)
    {
        WorldBackup Backup(double hours, BackupReason reason, double size, bool kept = false) => new()
        {
            Id = Now.AddHours(-hours).ToString("yyyyMMdd-HHmmss"), World = server.World, CreatedUtc = Now.AddHours(-hours), Reason = reason,
            SizeBytes = (long)(size * MB), Kept = kept, HasServerFiles = true
        };
        return new BackupStatus
        {
            World = server.World, NextUtc = Now.AddMinutes(38), Folder = @"D:\Torch2\Manager\Data\Backups\frontier",
            Options = new() { SecondFolder = @"E:\Backups" },
            Backups =
            [
                Backup(0.4, BackupReason.Scheduled, 212), Backup(1.4, BackupReason.Scheduled, 211), Backup(2.1, BackupReason.BeforeModChange, 211),
                Backup(3.4, BackupReason.Scheduled, 209), Backup(5.4, BackupReason.Scheduled, 208), Backup(9, BackupReason.Manual, 207, kept: true),
                Backup(30, BackupReason.BeforeUpdate, 201), Backup(54, BackupReason.Scheduled, 196), Backup(78, BackupReason.Scheduled, 190)
            ]
        };
    }

    private static PerformanceReport Performance(Server? only, Server[] all)
    {
        const int points = 120;
        double Wave(int i, double speed, double phase) => Math.Sin(i / speed + phase) * 0.6 + Math.Sin(i / (speed * 0.31) + phase * 2) * 0.4;

        PerformancePoint Point(Server? server, int i)
        {
            var cpu = server?.Cpu ?? all.Sum(s => s.Cpu) + 4;
            var memory = server?.Memory ?? all.Sum(s => s.Memory) + 5.5;
            var isOn = server == null || server.State == ServerState.Running;
            var point = new PerformancePoint { TimeUtc = Now.AddMinutes((i - points + 1) * 0.5), Disk = (long)((server == null ? 186 : 24) * GB) };
            if (!isOn)
                return point;
            point.Cpu = cpu * (1 + 0.16 * Wave(i, 13, cpu));
            point.CpuPeak = point.Cpu * 1.12;
            point.Memory = (long)(memory * (1 + 0.03 * Wave(i, 29, memory)) * GB);
            point.MemoryPeak = point.Memory + 90 * MB;
            if (server != null)
            {
                point.SimSpeed = Math.Min(1, server.SimSpeed + 0.02 * Wave(i, 9, cpu));
                point.SimSpeedLow = point.SimSpeed - 0.02;
            }

            return point;
        }

        ServerPerformance Use(Server server) => new()
        {
            ServerId = server.Id, Name = server.Name, IsOn = server.State == ServerState.Running, Now = Point(server, points - 1), Average = Point(server, points / 2),
            ManagedMemory = server.State == ServerState.Running ? (long)(server.Memory * 0.7 * GB) : null,
            Disk = new()
            {
                MeasuredUtc = Now.AddMinutes(-12), Backups = (long)(18.2 * GB), Total = (long)(24 * GB),
                Folders = [new() { Name = "Saves", Bytes = (long)(4.1 * GB) }, new() { Name = "Mods", Bytes = (long)(1.2 * GB) }, new() { Name = "Logs", Bytes = 480 * MB }]
            }
        };

        return new PerformanceReport
        {
            FromUtc = Now.AddHours(-1), ToUtc = Now, Cores = 16, TotalMemory = 64 * GB, TotalDisk = 1000 * GB, FreeDisk = 612 * GB,
            Now = Point(only, points - 1), History = [.. Enumerable.Range(0, points).Select(i => Point(only, i))], Servers = [.. all.Select(Use)],
            Shared = [new() { Name = "Game files", Bytes = 11 * GB }, new() { Name = "Mods", Bytes = 6 * GB }]
        };
    }

    private static List<AddOnStatus> AddOns() =>
    [
        new()
        {
            GameId = "se1", Id = "torch", Name = "Old Torch plugins", AvailableVersion = "1.0.0",
            Description = "Lets Space Engineers servers run plugins that were made for the old Torch."
        }
    ];

    private static ImportPreview Import() => new()
    {
        Folder = @"C:\Torch", DataFolder = @"C:\Torch\Instance", Name = "Asteroid Outpost", FreeSpace = 640 * GB, GameId = "se1", AddOn = "torch",
        Worlds =
        [
            new() { Name = "Asteroid Belt", Size = 412 * MB, IsActive = true, SavedUtc = Now },
            new() { Name = "Old Season", Size = 268 * MB, SavedUtc = Now.AddDays(-90) }
        ],
        Settings = ["Port 27016", "Server password", "3 administrators", "12 banned players", "Starts with the machine", "Restarts after a crash"],
        Plugins =
        [
            new() { Id = "torch-1", Name = "Essentials", Version = "1.7.7", IsActive = true },
            new() { Id = "torch-2", Name = "Quantum Hangar", Version = "3.2.73", IsActive = true }
        ],
        Files =
        [
            new() { Name = "Essentials.cfg", Size = 6200 },
            new() { Name = "QuantumHangar", Size = 38 * MB },
            new() { Name = "QuantumHangar.cfg", Size = 4100 },
            new() { Name = "ranks.json", Size = 1900 },
            new() { Name = "ShipExport.cfg", Size = 900, NamesOldFolder = true }
        ]
    };

    private static FolderListing Files() => new()
    {
        Path = "Saves/Star System/Storage", IsServerOn = true,
        Shortcuts =
        [
            new() { Name = "Mod settings", Path = "Saves/Star System/Storage" }, new() { Name = "Mod settings of the whole server", Path = "Storage" },
            new() { Name = "Plugin files", Path = "PluginData" }, new() { Name = "Worlds", Path = "Saves" }, new() { Name = "Logs", Path = "Logs" }
        ],
        Entries =
        [
            new() { Name = "1002.sbm_OreScanner", IsFolder = true, Label = "Better Ore Scanner", ModifiedUtc = Now.AddDays(-9) },
            new() { Name = "1003.sbm_PaintShop", IsFolder = true, Label = "Paint Shop", ModifiedUtc = Now.AddDays(-30) },
            new() { Name = "CargoLabels.xml", Size = 4_300, ModifiedUtc = Now.AddHours(-3), IsWaiting = true },
            new() { Name = "NightLights.cfg", Size = 910, ModifiedUtc = Now.AddDays(-2) },
            new() { Name = "SturdyConveyors.xml", Size = 12_800, ModifiedUtc = Now.AddDays(-12) }
        ]
    };

    /// <summary>What a page asked for that isn't here. Its picture shows an error then, so the run fails.</summary>
    public static ConcurrentBag<string> Missing { get; } = [];

    private static OperationResult Unknown(string operation)
    {
        Missing.Add(operation);
        return OperationResult.Fail("This isn't part of the pictures.");
    }

    public const string TextFile = "Saves/Star System/Storage/NightLights.cfg";

    public const string Text = """
        # Night Lights
        [General]
        Enabled = true
        Brightness = 40
        OnlyNearPlayers = true

        [Colours]
        Hangar = 255, 214, 170
        Outside = 190, 220, 255

        """;

    private static List<FileChange> FileChanges() =>
    [
        new() { Id = "3", Path = "Saves/Star System/Storage/CargoLabels.xml", User = "Alex", AtUtc = Now.AddHours(-3), Size = 4_200 },
        new() { Id = "2", Path = TextFile, User = "Sam", AtUtc = Now.AddDays(-2), Size = 900 },
        new() { Id = "1", Path = "PluginData/daily-rewards/rewards.txt", Kind = FileChangeKind.Added, User = "Alex", AtUtc = Now.AddDays(-6) }
    ];

    private static List<LogFileInfo> LogFiles() =>
    [
        .. Enumerable.Range(0, 7).SelectMany(day => new[] { ("torch2", 180_000), ("Keen", 2_400_000) }.Select(file => new LogFileInfo
        {
            Name = $"{file.Item1}-{Now.AddDays(-day):yyyy-MM-dd}.log", Size = file.Item2 - day * 21_000, ChangedUtc = day == 0 ? Now : Now.Date.AddDays(1 - day).AddMinutes(-1)
        }))
    ];

    // The settings and the page of Examples/WelcomePlugin.
    private static PluginSettings PluginSettings() => new()
    {
        Fields =
        [
            new() { Key = "FirstGreeting", Label = "Greeting for new players", Description = "{name} becomes the player's name. Empty for no greeting", Default = SettingValues.ToElement("Welcome to the server, {name}!") },
            new() { Key = "Greeting", Label = "Greeting for players who were here before", Description = "{name} becomes the player's name, and {visits} the number of visits", Default = SettingValues.ToElement("Welcome back, {name}! This is visit {visits}.") },
            new() { Key = "Author", Label = "Who says it", Required = true, Default = SettingValues.ToElement("Server") },
            new() { Key = "Everyone", Label = "Show it to everyone", Type = SettingType.Boolean, Default = SettingValues.ToElement(false) }
        ]
    };

    private static PageModel PluginPage()
    {
        PageRow Row(int i, int visits) => new() { Key = $"{i}", Cells = [Names[i], $"{visits}"], Buttons = [new() { Id = "forget", Label = "Forget", Destructive = true }] };
        return new()
        {
            Title = "Visits", RefreshSeconds = 10,
            Blocks =
            [
                new() { Kind = PageBlockKind.Values, Rows = [new() { Cells = ["Players online", "14"] }, new() { Cells = ["Players who were ever here", "18"] }] },
                new() { Kind = PageBlockKind.Heading, Text = "Players" },
                new() { Kind = PageBlockKind.Table, Columns = ["Name", "Visits"], Rows = [Row(3, 41), Row(5, 33), Row(0, 12), Row(9, 7), Row(1, 3)] },
                new()
                {
                    Kind = PageBlockKind.Form, Text = "Message to everyone", Buttons = [new() { Id = "send", Label = "Send" }],
                    Fields = [new() { Key = "Text", Label = "Message", Required = true }]
                }
            ]
        };
    }

    private static readonly PluginPermission[] MarketPermissions =
    [
        new() { Id = "view", Name = "See the market", Description = "Open the page with all offers" },
        new() { Id = "remove", Name = "Remove offers", Description = "Take a ship off the market", Careful = "The seller has to offer it again" }
    ];

    /// <summary>Plugins for the website's list. There is nothing in their libraries, because no server ever loads them.</summary>
    public static IEnumerable<Stream> PluginPackages()
    {
        (string Id, string Name, string Version, string Description)[] plugins =
        [
            ("welcome", "Welcome", "1.0.0", "Greets players and counts their visits."),
            ("daily-rewards", "Daily Rewards", "2.3.1", "Gives players something for coming back every day."),
            ("daily-rewards", "Daily Rewards", "2.4.0", "Gives players something for coming back every day."),
            ("ship-market", "Ship Market", "0.9.0", "Lets players sell ships to each other."),
            ("quiet-hours", "Quiet Hours", "1.2.0", "Turns off fights between players at night.")
        ];
        foreach (var plugin in plugins)
        {
            var package = new MemoryStream();
            using (var zip = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var manifest = zip.CreateEntry(PluginPackage.ManifestFile).Open())
                    JsonSerializer.Serialize(manifest, new { id = plugin.Id, name = plugin.Name, version = plugin.Version, description = plugin.Description, author = "Alex", game = "se1", server = "Plugin.dll", apiVersion = 1, permissions = plugin.Id == "ship-market" ? MarketPermissions : [] });
                zip.CreateEntry($"{PluginPackage.ServerFolder}/Plugin.dll");
            }

            package.Position = 0;
            yield return package;
        }
    }

    private static LogLine[] Log(Server server)
    {
        var lines = new (string Logger, string Level, string Text)[]
        {
            ("Manager", "Info", "Starting the server"),
            ("Install", "Info", "The game is up to date"),
            ("Torch2.SE1.Services.ModService", "Info", $"{ModDetails.Length} mods are ready"),
            ("Keen", "Info", $"Loading world: {server.World}"),
            ("Keen", "Info", "Session loaded"),
            ("Torch2.SE1.Services.PluginService", "Info", "Loaded Welcome 1.0.0"),
            ("Torch2.SE1.Services.PluginService", "Info", "Loaded Daily Rewards 2.3.1"),
            ("Keen", "Warn", "Cargo Labels: a texture wasn't found, using the standard one"),
            ("Welcome", "Info", "Moonpie joined for the 12th time"),
            ("Keen", "Info", "World saved in 412 ms"),
            ("Torch2.SE1.Services.BackupService", "Info", "The world was backed up"),
            ("Welcome", "Info", "RustyDrill joined for the 3rd time"),
            ("Keen", "Warn", "Sim speed was below 0.90 for 8 seconds"),
            ("Daily Rewards", "Info", "Gave today's reward to 6 players"),
            ("Daily Rewards", "Error", "Couldn't save the rewards file, trying again"),
            ("Daily Rewards", "Info", "Saved the rewards file"),
            ("Keen", "Info", "World saved in 398 ms")
        };
        if (server.State != ServerState.Running)
            lines = [("Manager", "Info", "Stopping the server"), ("Keen", "Info", "World saved in 240 ms"), ("Manager", "Info", "The server stopped")];
        else if (server.Id != Main)
            lines = [.. lines.Where(line => line.Logger != "Daily Rewards" && !line.Text.Contains("Daily Rewards") && !line.Text.Contains(server.Port % 2 == 0 ? "Cargo" : "Sim speed"))];
        return [.. lines.Select((line, i) => new LogLine { LoggerName = line.Logger, Level = line.Level, Message = line.Text, Timestamp = Now.AddMinutes((i - lines.Length) * 3.7 - server.Port % 5) })];
    }

    private static IEnumerable<ChatMessage> Chat() =>
        new[] { ("Moonpie", "Anyone near the ice lake?"), ("RustyDrill", "Yes, bring a drill"), ("Nyx", "New station is up, come and see!") }
            .Select((line, i) => new ChatMessage { SteamId = 76561190000000001 + (ulong)i, DisplayName = line.Item1, Message = line.Item2, Channel = "Global", Timestamp = Now.AddMinutes(i - 9) });
}

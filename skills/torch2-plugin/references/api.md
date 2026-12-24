# The library

Everything is in the namespace `Torch2.PluginsAPI`.

## What constructors can ask for

The class that inherits `ServerPlugin`, `[PluginService]` classes, `[Commands]` classes and `ServerPage` classes can all ask for these. The first two are made once. Commands and pages are made again for each use, so keep nothing in their fields.

| Type | Members |
|---|---|
| `IServer` | `Id`, `Name`, `World`, `DataFolder`, `IsRunning`, `RunOnGameThreadAsync(Action)`, `RunOnGameThreadAsync<T>(Func<T>)`, `RestartAsync(reason)` |
| `IPlayers` | `Online`, events `Joined` and `Left` |
| `IChat` | `Send(message, author = "Server", to = null)`, event `Received` |
| `ICommands` | Events `Running`, `Finished` and `Unknown`, for the commands of all Torch2 plugins |
| `ILog` | `Debug`, `Info`, `Warn(message, exception)`, `Error(message, exception)` |
| `IPluginInfo` | `Id`, `Name`, `Version`, `DataFolder`, `PackageFolder` |
| `ISettings<T>` | `Value`, `Save()`, event `Changed` |
| `IWebsite` | `Publish(name, payload)`, `OnCall<TRequest, TAnswer>(name, answer)`, `OnCall<TRequest, TAnswer>(name, permission, answer)`. Only for plugins with a website part |

- `IPlayers.Online`, `IChat.Send` and `ILog` work from any thread. Messages sent before the world has loaded are lost.
- `RunOnGameThreadAsync` fails with an `InvalidOperationException` while no world is loaded. On the game's thread it runs at once.
- `RestartAsync` stops the server cleanly and starts it again. It doesn't warn players.
- `Player` has `SteamId`, `Name` and `Rank`. It is a snapshot, so store the `SteamId` and not the object.
- Ranks from low to high: `Player`, `Scripter`, `Moderator`, `SpaceMaster`, `Admin`, `Owner`.

### Signatures

```
// IServer
string Id, Name, World, DataFolder;  bool IsRunning;
Task RunOnGameThreadAsync(Action action);  Task<T> RunOnGameThreadAsync<T>(Func<T> function);  Task RestartAsync(string reason);
// IPlayers
IReadOnlyList<Player> Online;  event Action<Player> Joined, Left;
// Player
ulong SteamId;  string Name;  PlayerRank Rank;
// IChat
void Send(string message, string author = "Server", Player? to = null);  event Action<ChatMessage> Received;
// ChatMessage
Player Player;  string Text, Channel;  bool Block { get; set; }
// ILog
void Debug(string message);  void Info(string message);
void Warn(string message, Exception? exception = null);  void Error(string message, Exception? exception = null);
// ISettings<T>
T Value;  event Action<T> Changed;  void Save();
// ICommands
event Action<CommandRun> Running, Finished, Unknown;
// CommandRun
string Text;  ICommandCaller Caller;  string? Refusal { get; set; }  bool Handled { get; set; }  Exception? Error { get; set; }
// ICommandCaller
Player? Player;  void Respond(string message);
// PageBuilder
IWebsiteUser User;
void Heading(string text);  void Text(string text);  void Message(string text, MessageKind kind = MessageKind.Info);  // Info, Success, Warning, Error
void Value(string label, object? value);
void Button(string label, Func<string?> press, string? confirm = null, bool destructive = false);
void Table<T>(IEnumerable<T> rows, Func<T, object> key, Action<TableBuilder<T>> describe, string empty = "Nothing here yet.");
void Form<T>(string title, T values, Func<T, string?> submit, string button = "Save");
// IWebsiteUser
string Name;  bool Can(string permission);  // An id from plugin.json
// TableBuilder<T>
TableBuilder<T> Column(string title, Func<T, object?> value);
TableBuilder<T> Button(string label, Func<T, string?> press, Func<T, string>? confirm = null, bool destructive = false);
```

The code of a button or form can also return `Task<string?>`.

## Your own services

```csharp
[PluginService]
public sealed class Scores(IPluginInfo plugin) { }

[PluginService(As = typeof(IBank), Shared = true)]
public sealed class Bank : IBank { }
```

- One object for each server. With `As`, others ask for that type and not for the class.
- `Shared = true` also gives it to plugins that depend on this one. See [packaging.md](packaging.md).
- A service is made when something first asks for it. Shared ones are always made.
- An `IDisposable` service is disposed when the server stops.
- A constructor that asks for something unknown stops the plugin from loading.

## Storing data

The library has nothing for it, so write files in `IPluginInfo.DataFolder`. For JSON, `dotnet add package System.Text.Json` and ship what the build puts in the output.

```csharp
[PluginService]
public sealed class Scores
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly Dictionary<ulong, int> _points;

    public Scores(IPluginInfo plugin)
    {
        _file = Path.Combine(plugin.DataFolder, "scores.json");
        _points = File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<ulong, int>>(File.ReadAllText(_file))! : new();
    }

    public int Add(ulong steamId, int points)
    {
        lock (_lock)
        {
            _points.TryGetValue(steamId, out var before);
            _points[steamId] = before + points;
            Save();
            return before + points;
        }
    }

    // Writes another file first, so a crash halfway leaves the old one.
    private void Save()
    {
        var temporary = _file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_points));
        if (File.Exists(_file))
            File.Replace(temporary, _file, null);
        else
            File.Move(temporary, _file);
    }
}
```

- When a file can't be read, let the constructor fail. The plugin then doesn't load, and the data isn't written over.
- Saving at each change is fine for small files that change seldom. Otherwise save from a timer every half a minute or so, and in `WorldClosing`.
- Don't use the names `settings.json` and `description.json`, which the server writes itself.

## Settings

One ordinary class with a constructor without parameters. Properties with `[Setting("Label")]` need a public `get` and `set`. The value a property starts with is its default.

- Types: `string`, `bool`, `int`, `float`, `double`, `decimal`, enums, and nullable versions of these. Not `long`, dates, lists or other classes. For a Steam ID use text and `ulong.TryParse`. For a list, use `Multiline = true` and split the lines.
- Options: `Description`, `Group`, `Min`, `Max`, `Required`, `Multiline`, `Secret`, `NeedsRestart`.
- `Secret` hides the value from the website, for passwords and keys. It is still plain text in the server's `settings.json`.
- `NeedsRestart` only tells people. Use it for what the plugin reads once, for example in `StartingAsync`.
- `Min` and `Max` are numbers of the type `double`, and also work with fractions.
- The website checks `Min`, `Max` and `Required`, so the plugin doesn't have to.
- The class is found because a public constructor asks for `ISettings<T>`. Without that, there are no settings.
- `Changed` can run on any thread. After changing `Value` in code, call `Save()`. That doesn't raise `Changed`.
- The file is `settings.json` in the plugin's data folder, with property names in camelCase. A renamed property starts with its default again.
- The website knows the settings after the server started once with the plugin.

## Commands

```csharp
[Commands("bank", "Money")]
public sealed class BankCommands(IBank bank)
{
    [Command("", "Shows your money", Rank = PlayerRank.Player)]
    public string Show(ICommandCaller caller) => caller.Player is { } player
        ? $"You have {bank.Get(player.SteamId)}."
        : throw new PluginException("Only players have money.");

    [Command("give", "Gives a player money")]
    public string Give(Player player, int amount, string reason = "") { bank.Add(player.SteamId, amount); return "Done."; }
}
```

- `!bank give "Bob Smith" 50 for the ship` in the chat, `bank give "Bob Smith" 50 for the ship` in the console. An empty name is for the group's word alone.
- Parameters: `string`, `bool` (yes, no, on, off, true, false, 1, 0), `int`, `long`, `ulong`, `float`, `double`, enums, nullable versions, `Player`, and `ICommandCaller`. Any other type stops the plugin from loading.
- `string` as the last parameter takes the rest of the line. Quotes keep words together, and are removed before the method gets the text. Parameters with a default value can be left out.
- `Player` is someone who is online: by name, the start of a name, or Steam ID. For players who are offline, take text.
- Return `string`, `Task<string>`, `void` or `Task`. Use `caller.Respond(...)` for more than one answer, before the method's task ends.
- An answer can have several lines, with `\n` between them.
- Methods have to be public and not static. Names are one word that starts with a letter, then letters, digits, `-` and `_`.
- A command starts on the game's thread. After an `await`, don't count on that.
- The group's word has to be unique among all plugins of the server, and can't be `help`. If the server's console has a command with that word, such as `server`, the plugin's works in the chat only.
- `!help` lists what the player can use, so don't write a help command.
- `ICommands.Running` can stop a command by setting `Refusal`. `Unknown` handles words that no plugin has, by setting `Handled`.

## Chat and players

- `IChat.Received` runs on the game's thread before others see the message. `Block = true` hides it. `Channel` is `Global`, `Faction` or `Private`. It doesn't get commands.
- `Joined` and `Left` run on the game's thread, and are only about people, not characters that the game controls. In `Joined` the player is already in `Online`, and in `Left` no longer.
- Don't count on `Left` when the server stops. Finish what is about players who are still online in `WorldClosing`.
- The server catches and logs an exception in an event handler, and goes on.
- Events don't need to be unsubscribed when the server stops.

## Pages on the website

```csharp
[Page("Bank", RefreshSeconds = 10)]
public sealed class BankPage(IBank bank) : ServerPage
{
    public override void Build(PageBuilder page)
    {
        page.Value("Accounts", bank.All.Count);
        page.Heading("Players");
        page.Table(bank.All, a => a.SteamId, table => table
            .Column("Name", a => a.Name)
            .Column("Money", a => a.Money)
            .Button("Reset", a => { bank.Reset(a.SteamId); return $"Reset {a.Name}."; },
                a => $"Reset the money of {a.Name}?", destructive: true),
            empty: "Nobody has money yet.");
        page.Form("Give everyone money", new Gift(), gift => { bank.AddToAll(gift.Amount); return "Done."; }, "Give");
    }

    public sealed class Gift
    {
        [Setting("Amount", Min = 1)]
        public int Amount { get; set; } = 100;
    }
}
```

- Parts: `Heading`, `Text`, `Message` (with a `MessageKind`), `Value`, `Button`, `Table`, `Form`.
- Every page class needs `[Page]`, and class names have to differ, also between namespaces.
- `Build` runs on the game's thread, so only read what is already in memory. It needs a loaded world.
- The code of a button or form starts on the game's thread, and can be `async`. The text it returns is shown. `null` shows nothing.
- Buttons need different labels, forms need different titles, and rows need different keys that stay the same when the page is built again.
- A table shows the first 1000 rows and leaves out the rest, so sort first.
- `Value` and `Column` take any object. `bool` becomes Yes or No, `DateTime` a short date and time, numbers have a point for decimals, and `null` is empty. Turn a `TimeSpan` into text yourself.
- A form's class follows the rules for settings, but needs no `ISettings<T>`.
- Order several pages with `Order` in `[Page]`.
- `Permission` in `[Page]` and `page.User.Can("id")` use the permissions in `plugin.json`. See "Permissions" in [SKILL.md](../SKILL.md). `page.User.Name` is who looks at the page.

A page can't have pictures, charts or its own layout. For those, a plugin can have a website part, a Razor class library for .NET 10. It needs a clone of the Torch2 repository to build, someone has to turn it on on the website, and it can do everything the website can. Offer it only when a page like the one above isn't enough. `Examples/WelcomePlugin/Web` in the repository is an example. There, `[PluginPage]` has a `Permission` too, and `Can("id")` says what the visitor may do. That only hides things, so the server's side checks again: `OnCall` without a permission needs "Use plugin pages", and the one with a permission needs that one and gets the user.

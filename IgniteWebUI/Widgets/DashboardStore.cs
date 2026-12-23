using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IgniteWebUI.Widgets;

/// <summary>
/// Saves dashboards as one file each. Everyone shares them. Nothing here depends on which dashboard somebody has open.
/// </summary>
public sealed class DashboardStore(string directory, ILogger<DashboardStore> logger)
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<WidgetPlacement>> _saved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>Raised with the dashboard's id after somebody saved it.</summary>
    public event Action<string>? Changed;

    /// <summary>The saved dashboard, or null when nobody has changed it.</summary>
    public IReadOnlyList<WidgetPlacement>? Load(string id)
    {
        if (_saved.TryGetValue(id, out var known))
            return known;

        lock (_gate)
        {
            var loaded = Read(FileOf(id), json => json.Deserialize<List<WidgetPlacement>>(WidgetPlacement.Json))
                ?? Read(OldFileOf(id), OldDashboard.Convert);
            if (loaded == null)
                return null;
            return _saved[id] = WidgetLayout.Settle(loaded);
        }
    }

    public void Save(string id, IReadOnlyList<WidgetPlacement> widgets)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            var temporary = FileOf(id) + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(WidgetLayout.Sorted(widgets), WidgetPlacement.Json));
            File.Move(temporary, FileOf(id), overwrite: true);
            _saved[id] = widgets;
        }

        Changed?.Invoke(id);
    }

    private string FileOf(string id) => Path.Combine(directory, $"dashboard_{id}.json");

    // These are only read, so an older version of the website still finds its own files.
    private string OldFileOf(string id) => Path.Combine(directory, $"layout_{(id == DefaultDashboards.HomeId ? "dashboard" : "instance-overview-" + id)}.json");

    private List<WidgetPlacement>? Read(string file, Func<JsonElement, List<WidgetPlacement>?> convert)
    {
        if (!File.Exists(file))
            return null;

        try
        {
            return convert(JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file)));
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            logger.LogWarning("Couldn't read the dashboard {File}: {Reason}", file, ex.Message);
            return null;
        }
    }
}

/// <summary>Reads dashboards from before widgets had their own settings and sizes.</summary>
internal static class OldDashboard
{
    // An old row was at least 160 pixels high and grew with its content.
    private const int RowsPerOldRow = 3;

    // Several old widgets are now one widget with a setting.
    private static readonly Dictionary<string, (string Type, string? Setting, object? Value, string? Title)> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["core.welcome"] = ("core.note", null, null, null),
        ["core.active_instances"] = ("core.servers", "ShowActions", false, null),
        ["core.server_status"] = ("core.servers", "ShowActions", false, null),
        ["core.quick_actions"] = ("core.servers", null, null, null),
        ["core.quick_stats"] = ("core.totals", null, null, null),
        ["core.recent_logs"] = ("core.log", null, null, null),
        ["core.errors"] = ("core.log", "ProblemsOnly", true, "Warnings and errors"),
        ["instance.info"] = ("server.info", null, null, null),
        ["instance.simspeed"] = ("server.metric", "Metric", ServerMetric.SimSpeed, "Sim speed"),
        ["instance.players"] = ("server.metric", "Metric", ServerMetric.Players, "Players"),
        ["instance.grids"] = ("server.metric", "Metric", ServerMetric.Grids, "Grids")
    };

    public static List<WidgetPlacement>? Convert(JsonElement json)
    {
        var result = new List<WidgetPlacement>();
        foreach (var old in json.Deserialize<List<OldWidget>>() ?? [])
        {
            if (!old.Visible)
                continue;

            var (type, setting, value, title) = Types.GetValueOrDefault(old.WidgetId, (old.WidgetId, null, null, null));
            var settings = new Dictionary<string, JsonElement>();
            if (old.Config.TryGetValue("InstanceId", out var server) && server.ValueKind == JsonValueKind.String && server.GetString() is { Length: > 0 })
                settings["Server"] = server;
            if (type == "server.metric" && !(old.Config.TryGetValue("ShowGraph", out var graph) && graph.ValueKind == JsonValueKind.True))
                settings["ShowGraph"] = JsonSerializer.SerializeToElement(false);
            if (setting != null)
                settings[setting] = JsonSerializer.SerializeToElement(value, WidgetPlacement.Json);

            result.Add(new()
            {
                Type = type, Title = title, Settings = settings, X = old.Col, Y = old.Row * RowsPerOldRow,
                Width = old.ColSpan, Height = old.RowSpan * RowsPerOldRow
            });
        }

        return result.Count > 0 ? result : null;
    }

    private sealed class OldWidget
    {
        [JsonRequired] public string WidgetId { get; set; } = "";
        public int Col { get; set; }
        public int Row { get; set; }
        public int ColSpan { get; set; } = 6;
        public int RowSpan { get; set; } = 1;
        public bool Visible { get; set; } = true;
        public Dictionary<string, JsonElement> Config { get; set; } = [];
    }
}

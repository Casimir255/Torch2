using System.Text.Json;
using System.Text.Json.Serialization;

namespace IgniteWebUI.Widgets;

/// <summary>One widget on a dashboard. Never changes, so tabs can share it. A change makes a new one.</summary>
public sealed record WidgetPlacement
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>The id of its <see cref="WidgetAttribute"/>.</summary>
    public required string Type { get; init; }

    /// <summary>What users call it, or null for the name of its type.</summary>
    public string? Title { get; init; }

    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Only the settings that differ from the default.</summary>
    public IReadOnlyDictionary<string, JsonElement> Settings { get; init; } = new Dictionary<string, JsonElement>();

    public static WidgetPlacement At(string type, int x, int y, int width, int height, params (string Name, object Value)[] settings) => new()
    {
        Type = type, X = x, Y = y, Width = width, Height = height,
        Settings = settings.ToDictionary(s => s.Name, s => JsonSerializer.SerializeToElement(s.Value, Json))
    };
}

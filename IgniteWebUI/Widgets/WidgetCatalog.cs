using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.Widgets;

/// <summary>A kind of widget, as read from its attributes.</summary>
public sealed record WidgetType(Type Component, WidgetAttribute Info, IReadOnlyList<WidgetSetting> Settings, string? Plugin)
{
    /// <summary>What to give the component. Values that can't be read become the default.</summary>
    public Dictionary<string, object?> ReadSettings(WidgetPlacement placement) => Settings.ToDictionary(
        s => s.Name,
        s => placement.Settings.TryGetValue(s.Name, out var value) ? s.Read(value) : s.Default);

    /// <summary>The first setting the widget can't work without, or null when it has everything.</summary>
    public WidgetSetting? MissingSetting(WidgetPlacement placement, bool onServerPage)
    {
        var values = ReadSettings(placement);
        return Settings.FirstOrDefault(s => s.Info.Required && values[s.Name] is null or "" && !(onServerPage && s.Info.Options == typeof(ServerOptions)));
    }
}

/// <summary>Something users can add to a dashboard: a widget, or a ready-made version of one.</summary>
public sealed record ReadyWidget(string Key, string Name, string Description, string Icon, string Category, WidgetType Type, WidgetPlacement Placement);

public sealed record WidgetSetting(string Name, Type Type, WidgetSettingAttribute Info, object? Default)
{
    public object? Read(JsonElement value)
    {
        try
        {
            return value.Deserialize(Type, WidgetPlacement.Json) ?? Default;
        }
        catch (JsonException)
        {
            return Default;
        }
    }
}

/// <summary>Every kind of widget that can be put on a dashboard.</summary>
public sealed class WidgetCatalog(IServiceScopeFactory services, InstanceManager servers, ILogger<WidgetCatalog> logger)
{
    private readonly ConcurrentDictionary<string, WidgetType> _types = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ReadyWidget> _ready = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What users can add, by category. Plugins come last.</summary>
    public IEnumerable<IGrouping<string, ReadyWidget>> Ready => _ready.Values
        .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
        .GroupBy(r => r.Category)
        .OrderBy(g => Array.IndexOf(WidgetCategories.Order, g.Key) is >= 0 and var known ? known : int.MaxValue)
        .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

    public ReadyWidget? FindReady(string key) => _ready.GetValueOrDefault(key);

    public WidgetType? Find(string id) => _types.GetValueOrDefault(id);

    /// <summary>What somebody can choose for a setting, without the servers they can't see. Empty when its <see cref="IWidgetOptions"/> fails.</summary>
    public List<WidgetOption> OptionsOf(WidgetSetting setting, MyAccess access)
    {
        try
        {
            using var scope = services.CreateScope();
            return [.. ((IWidgetOptions)ActivatorUtilities.CreateInstance(scope.ServiceProvider, setting.Info.Options!)).GetOptions()
                .Where(o => servers.GetInstanceByID(o.Value) is not { } server || access.CanView(server))];
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't list the choices from {Options}", setting.Info.Options);
            return [];
        }
    }

    /// <summary>Adds all widgets of an assembly. A widget with a mistake is skipped and logged.</summary>
    public void AddFrom(Assembly assembly, string? plugin = null)
    {
        foreach (var component in assembly.GetTypes())
        {
            if (component.GetCustomAttribute<WidgetAttribute>() is not { } info)
                continue;

            try
            {
                var type = Read(component, info, plugin);
                var ready = ReadReady(type);
                if (_types.TryAdd(info.Id, type))
                    ready.ForEach(r => _ready[r.Key] = r);
                else
                    logger.LogWarning("Skipped the widget {Component}, because the id '{Id}' is already taken", component, info.Id);
            }
            catch (Exception ex)
            {
                logger.LogError("Skipped the widget {Component}: {Reason}", component, (ex.InnerException ?? ex).Message);
            }
        }
    }

    private static List<ReadyWidget> ReadReady(WidgetType type)
    {
        var info = type.Info;
        var category = info.Category.Length > 0 ? info.Category : type.Plugin ?? WidgetCategories.Other;
        var plain = WidgetPlacement.At(info.Id, 0, 0, info.Width, info.Height);
        var ready = new List<ReadyWidget>();
        if (info.Listed)
            ready.Add(new(info.Id, info.Name, info.Description, info.Icon, category, type, plain));

        foreach (var one in type.Component.GetCustomAttributes<ReadyWidgetAttribute>())
        {
            if (one.Settings.Length % 2 != 0)
                throw new InvalidOperationException($"a setting of '{one.Name}' has no value");

            var settings = new Dictionary<string, JsonElement>();
            foreach (var pair in one.Settings.Chunk(2))
            {
                var setting = type.Settings.FirstOrDefault(s => s.Name == pair[0] as string);
                if (setting == null || pair[1]?.GetType() != setting.Type)
                    throw new InvalidOperationException($"'{one.Name}' has a wrong name or value for the setting {pair[0]}");
                settings[setting.Name] = JsonSerializer.SerializeToElement(pair[1], setting.Type, WidgetPlacement.Json);
            }

            ready.Add(new($"{info.Id}/{one.Name}", one.Name, one.Description, one.Icon.Length > 0 ? one.Icon : info.Icon, category, type,
                plain with { Title = one.Name, Settings = settings }));
        }

        return ready;
    }

    private static WidgetType Read(Type component, WidgetAttribute info, string? plugin)
    {
        if (!component.IsSubclassOf(typeof(WidgetBase)))
            throw new InvalidOperationException($"it has to inherit {nameof(WidgetBase)}");

        var sample = Activator.CreateInstance(component);
        var settings = new List<WidgetSetting>();
        foreach (var property in component.GetProperties())
        {
            if (property.GetCustomAttribute<WidgetSettingAttribute>() is not { } setting)
                continue;
            if (property.GetCustomAttribute<ParameterAttribute>() == null)
                throw new InvalidOperationException($"{property.Name} needs [Parameter]");

            var type = property.PropertyType;
            if (!type.IsEnum && type != typeof(bool) && type != typeof(int) && type != typeof(double) && type != typeof(string))
                throw new InvalidOperationException($"{property.Name} can't be a setting, because its type is {type.Name}");
            if (setting.Options != null && (type != typeof(string) || !setting.Options.IsAssignableTo(typeof(IWidgetOptions))))
                throw new InvalidOperationException($"{property.Name} needs to be a string with options from an {nameof(IWidgetOptions)}");

            settings.Add(new(property.Name, type, setting, property.GetValue(sample) ?? (type == typeof(string) ? "" : null)));
        }

        return new(component, info, settings, plugin);
    }
}

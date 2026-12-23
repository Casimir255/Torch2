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
}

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
public sealed class WidgetCatalog(IServiceScopeFactory services, ILogger<WidgetCatalog> logger)
{
    private readonly ConcurrentDictionary<string, WidgetType> _types = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<WidgetType> All => _types.Values.OrderBy(t => t.Info.Name, StringComparer.OrdinalIgnoreCase);

    public WidgetType? Find(string id) => _types.GetValueOrDefault(id);

    /// <summary>What users can choose for a setting. Empty when its <see cref="IWidgetOptions"/> fails.</summary>
    public List<WidgetOption> OptionsOf(WidgetSetting setting)
    {
        try
        {
            using var scope = services.CreateScope();
            return [.. ((IWidgetOptions)ActivatorUtilities.CreateInstance(scope.ServiceProvider, setting.Info.Options!)).GetOptions()];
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
                if (!_types.TryAdd(info.Id, Read(component, info, plugin)))
                    logger.LogWarning("Skipped the widget {Component}, because the id '{Id}' is already taken", component, info.Id);
            }
            catch (Exception ex)
            {
                logger.LogError("Skipped the widget {Component}: {Reason}", component, (ex.InnerException ?? ex).Message);
            }
        }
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

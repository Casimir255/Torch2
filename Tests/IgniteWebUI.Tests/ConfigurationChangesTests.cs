using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteWebUI.Services.InstanceServices;
using Xunit;

namespace IgniteWebUI.Tests;

public class ConfigurationChangesTests
{
    private static readonly List<SettingField> Fields =
    [
        new() { Key = "port", Type = SettingType.Port, Default = SettingValues.ToElement(27016) },
        new() { Key = "text", Type = SettingType.MultilineText },
        new() { Key = "banned", Type = SettingType.MultilineText },
        new() { Key = "password", Type = SettingType.Secret }
    ];

    private readonly ServerConfiguration _saved;
    private readonly ServerConfiguration _form;

    public ConfigurationChangesTests()
    {
        _saved = new ServerConfiguration { Name = "Server", Settings = { ["text"] = SettingValues.ToElement("a\nb"), ["banned"] = SettingValues.ToElement("1") } }.Edit(Fields);
        _form = _saved.Edit(Fields);
    }

    [Fact]
    public void AnUntouchedFormHasNoChanges() => Assert.False(ConfigurationChanges.HasChanged(_saved, _form));

    [Fact]
    public void TheSameValuesInAnotherShapeAreNoChange()
    {
        _form.Settings["port"] = JsonSerializer.SerializeToElement((decimal?)27016.0m);
        _form.Settings["text"] = SettingValues.ToElement("a\r\nb");
        Assert.False(ConfigurationChanges.HasChanged(_saved, _form));
    }

    [Fact]
    public void OnlyWhatWasChangedIsSent()
    {
        _form.Settings["port"] = SettingValues.ToElement(27020);
        _form.Settings["text"] = SettingValues.ToElement<string?>(null);
        Assert.True(ConfigurationChanges.HasChanged(_saved, _form));
        Assert.Equal(["port", "text"], ConfigurationChanges.ChangedSettings(_saved, _form).Keys.Order());
    }

    [Fact]
    public void RemovingAPasswordIsAChange()
    {
        _form.Settings["password"] = SettingValues.ToElement("");
        Assert.True(ConfigurationChanges.HasChanged(_saved, _form));
    }

    [Fact]
    public void ANoteIsAChange()
    {
        _form.Notes = "Weekend server";
        Assert.True(ConfigurationChanges.HasChanged(_saved, _form));
    }
}

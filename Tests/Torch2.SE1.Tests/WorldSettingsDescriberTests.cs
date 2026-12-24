using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Torch2.API.Games;
using Torch2.SE1.Services;
using Xunit;

namespace Torch2.SE1.Tests;

public class WorldSettingsDescriberTests
{
#pragma warning disable CS0649
    private class Settings
    {
        [Display(Name = "Max  Players", Description = "First.\n Second."), Category("Players"), Range(2, 64)]
        public short MaxPlayers = 4;

        [Display(Name = "Speed"), Range(0, int.MaxValue)]
        public float Speed = 0.33f;

        [Display(Name = "Size"), Range(0, int.MaxValue)]
        public int Size = 7;

        [Display(Name = "Autosave")]
        public uint Autosave = 5;

        [Display(Name = "Death")]
        public bool? Death;

        [Display(Name = "Day")]
        public DayOfWeek Day = DayOfWeek.Friday;

        [Display(Name = "Kinds"), MyFlagEnum(typeof(Kinds))]
        public int KindsValue = 5;

        [Display(Name = "Limits")]
        public Map<string, short> Limits = new() { Dictionary = { ["Drill"] = 30 } };

        [Display(Name = "Hidden"), Browsable(false)]
        public int Hidden;

        [Display(Name = "")]
        public int Nameless;

        public int Undescribed;

        [Display(Name = "Unknown")]
        public List<string> Unknown = [];
    }
#pragma warning restore CS0649

    [Flags]
    private enum Kinds { None = 0, One = 1, Two = 2, Four = 4, Most = 6 }

    // Looks like the game's own ones, which are found by name.
    private class Map<TKey, TValue> where TKey : notnull
    {
        public Dictionary<TKey, TValue> Dictionary { get; } = [];
    }

    private class MyFlagEnumAttribute(Type enumType) : Attribute
    {
        public Type EnumType { get; } = enumType;
    }

    [Fact]
    public void Annotations_BecomeFields()
    {
        var settings = WorldSettingsDescriber.Describe(typeof(Settings)).ToDictionary(s => s.Field.Key);
        Assert.Equal(["MaxPlayers", "Speed", "Size", "Autosave", "Death", "Day", "KindsValue", "Limits"], settings.Keys);

        var players = settings["MaxPlayers"].Field;
        Assert.Equal(("Max Players", "First. Second.", "Players", SettingType.Integer), (players.Label, players.Description, players.Group, players.Type));
        Assert.Equal((2d, 64d, "4"), (players.Min, players.Max, players.Default.ToString()));

        Assert.Equal((SettingType.Decimal, "0.33"), (settings["Speed"].Field.Type, settings["Speed"].Field.Default.ToString()));
        Assert.Equal((0d, null), (settings["Size"].Field.Min, settings["Size"].Field.Max));
        Assert.Equal((0d, null), (settings["Autosave"].Field.Min, settings["Autosave"].Field.Max));
        Assert.Equal((SettingType.Boolean, "False"), (settings["Death"].Field.Type, settings["Death"].Field.Default.ToString()));
        Assert.Equal((SettingType.Choice, "Friday", 7), (settings["Day"].Field.Type, settings["Day"].Field.Default.ToString(), settings["Day"].Field.Options.Count));

        var kinds = settings["KindsValue"];
        Assert.Equal(["One", "Two", "Four"], kinds.Field.Options);
        Assert.Equal((SettingType.Flags, """["One","Four"]""", 4L), (kinds.Field.Type, kinds.Field.Default.ToString(), kinds.Flags["Four"]));
        Assert.Equal((SettingType.NumberMap, """{"Drill":30}""", 0d, 32767d), (settings["Limits"].Field.Type, settings["Limits"].Field.Default.ToString(), settings["Limits"].Field.Min, settings["Limits"].Field.Max));
    }
}

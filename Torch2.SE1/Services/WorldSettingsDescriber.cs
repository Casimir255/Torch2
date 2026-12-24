#nullable enable
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Torch2.SE1.Services
{
    /// <summary>
    /// Describes the game's world settings from the annotations in the game's own code. It only uses names, never the
    /// game's types, so it works with every version of the game and needs no change when a setting is added.
    /// </summary>
    public static class WorldSettingsDescriber
    {
        // The game's own server tool only offers these for a new world.
        private static readonly string[] OnlyForNewWorlds = { "ProceduralDensity", "ProceduralSeed", "DepositsCountCoefficient", "DepositSizeDenominator" };

        // Another value makes the game generate other asteroids and ore than the world already has.
        private static readonly string[] ShapeWorld = [.. OnlyForNewWorlds, "VoxelGeneratorVersion"];

        /// <summary>Describes the settings of the game in a folder. The game itself isn't started.</summary>
        public static int Run(string gameFolder, string outputFile)
        {
            try
            {
                var folder = Path.Combine(gameFolder, "DedicatedServer64");
                var loaded = new Dictionary<string, Assembly?>(StringComparer.OrdinalIgnoreCase);

                // Loaded from memory, so the files stay free for an update.
                Assembly? Load(string name)
                {
                    if (!loaded.TryGetValue(name, out var assembly))
                    {
                        var file = Path.Combine(folder, name + ".dll");
                        loaded[name] = assembly = File.Exists(file) ? Assembly.Load(File.ReadAllBytes(file)) : null;
                    }

                    return assembly;
                }

                AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Load(new AssemblyName(args.Name).Name);
                var type = (Load("VRage.Game") ?? throw new FileNotFoundException($"There is no VRage.Game.dll in {folder}."))
                    .GetType("VRage.Game.MyObjectBuilder_SessionSettings", throwOnError: true)!;
                File.WriteAllText(outputFile, JsonSerializer.Serialize(Describe(type), MachineProtocol.JsonOptions));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        public static List<SE1WorldSetting> Describe(Type type)
        {
            var defaults = Activator.CreateInstance(type)!;
            return type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(field => Describe(field, field.GetValue(defaults)))
                .OfType<SE1WorldSetting>()
                .ToList();
        }

        /// <summary>Null for fields that the game doesn't show either, or whose type can't be edited.</summary>
        private static SE1WorldSetting? Describe(FieldInfo member, object? standard)
        {
            var display = member.GetCustomAttribute<DisplayAttribute>();
            var label = Clean(display?.Name);
            if (label.Length == 0 || member.GetCustomAttribute<BrowsableAttribute>()?.Browsable == false)
                return null;

            var field = new SettingField
            {
                Key = member.Name,
                Label = label,
                Description = Clean(display!.Description),
                Group = member.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Others",
                ShapesWorld = Array.IndexOf(ShapeWorld, member.Name) >= 0
            };
            var setting = new SE1WorldSetting { Field = field };
            if (Array.IndexOf(OnlyForNewWorlds, member.Name) >= 0) // Contains would come from one of the game's libraries.
                field.Description = $"{field.Description} The game's own tool only offers this for new worlds.".Trim();

            var type = Nullable.GetUnderlyingType(member.FieldType) ?? member.FieldType;
            if (type == typeof(bool))
            {
                field.Type = SettingType.Boolean;
                field.Default = SettingValues.ToElement(standard is true);
            }
            else if (type == typeof(string))
            {
                field.Type = SettingType.Text;
                field.Default = SettingValues.ToElement(standard as string ?? "");
            }
            else if (type.IsEnum)
            {
                field.Type = SettingType.Choice;
                field.Options = Enum.GetNames(type).ToList();
                field.Default = SettingValues.ToElement(standard?.ToString());
            }
            else if (FlagsOf(member) is { } flags)
            {
                field.Type = SettingType.Flags;
                setting.Flags = flags;
                field.Options = flags.Keys.ToList();
                var sum = Convert.ToInt64(standard, CultureInfo.InvariantCulture);
                field.Default = SettingValues.ToElement(field.Options.Where(o => (sum & flags[o]) != 0));
            }
            else if (IsNumber(type, out var isWhole))
            {
                field.Type = isWhole ? SettingType.Integer : SettingType.Decimal;
                field.Default = standard == null ? null : SettingValues.ToElement(Convert.ToDecimal(standard, CultureInfo.InvariantCulture));
                SetLimits(field, type, member.GetCustomAttribute<RangeAttribute>());
            }
            else if (type.GetProperty("Dictionary")?.PropertyType is { IsGenericType: true } map
                     && map.GetGenericArguments() is { Length: 2 } types && types[0] == typeof(string) && IsNumber(types[1], out isWhole) && isWhole)
            {
                field.Type = SettingType.NumberMap;
                field.Min = 0;
                SetLimits(field, types[1], null);
                var entries = standard == null ? null : type.GetProperty("Dictionary")!.GetValue(standard) as IDictionary;
                field.Default = SettingValues.ToElement((entries?.Keys.Cast<string>() ?? Enumerable.Empty<string>())
                    .ToDictionary(key => key, key => Convert.ToInt64(entries![key], CultureInfo.InvariantCulture)));
            }
            else
            {
                return null;
            }

            return setting;
        }

        /// <summary>The flags of a number that stands for several choices, or null when it is a normal number.</summary>
        private static Dictionary<string, long>? FlagsOf(FieldInfo member)
        {
            var attribute = member.GetCustomAttributes().FirstOrDefault(a => a.GetType().Name == "MyFlagEnumAttribute");
            if (attribute?.GetType().GetProperty("EnumType")?.GetValue(attribute) is not Type type)
                return null;

            // Names for nothing or for a combination would only repeat the others.
            return Enum.GetNames(type)
                .Select(name => (Name: name, Value: Convert.ToInt64(Enum.Parse(type, name), CultureInfo.InvariantCulture)))
                .Where(flag => flag.Value > 0 && (flag.Value & (flag.Value - 1)) == 0)
                .ToDictionary(flag => flag.Name, flag => flag.Value);
        }

        private static bool IsNumber(Type type, out bool isWhole)
        {
            isWhole = Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64;
            return isWhole || Type.GetTypeCode(type) is TypeCode.Single or TypeCode.Double or TypeCode.Decimal;
        }

        /// <summary>Limits as large as the number itself allows say nothing to a person, so they are left out.</summary>
        private static void SetLimits(SettingField field, Type type, RangeAttribute? range)
        {
            var (min, max) = (double.MinValue, double.MaxValue);
            if (type == typeof(short) || type == typeof(ushort) || type == typeof(byte) || type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong))
            {
                min = Convert.ToDouble(type.GetField("MinValue")!.GetValue(null), CultureInfo.InvariantCulture);
                max = Convert.ToDouble(type.GetField("MaxValue")!.GetValue(null), CultureInfo.InvariantCulture);
            }

            if (range != null)
            {
                min = Math.Max(min, Convert.ToDouble(range.Minimum, CultureInfo.InvariantCulture));
                max = Math.Min(max, Convert.ToDouble(range.Maximum, CultureInfo.InvariantCulture));
            }

            field.Min = min <= int.MinValue ? field.Min : Math.Max(min, field.Min ?? min);
            field.Max = max >= (field.Type == SettingType.Decimal ? 1e15 : int.MaxValue - 1) ? null : max;
        }

        private static string Clean(string? text) => Regex.Replace(text ?? "", @"\s+", " ").Trim();
    }
}

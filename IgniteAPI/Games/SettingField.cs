using System.Collections.Generic;
using System.Text.Json;

namespace IgniteAPI.Games
{
    public enum SettingType
    {
        Text,
        MultilineText,
        Integer,
        Decimal,
        Boolean,
        Choice,

        /// <summary>A network port. Two servers on one machine can't use the same one.</summary>
        Port,

        /// <summary>A value that is written but never sent back to the website.</summary>
        Secret
    }

    /// <summary>Describes one value a user can enter, for a server setting or a feature action.</summary>
    public class SettingField
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Description { get; set; } = "";
        public string Group { get; set; } = "";
        public SettingType Type { get; set; } = SettingType.Text;
        public bool Required { get; set; }
        public JsonElement? Default { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }

        /// <summary>The allowed values when <see cref="Type"/> is <see cref="SettingType.Choice"/>.</summary>
        public List<string> Options { get; set; } = new();
    }
}

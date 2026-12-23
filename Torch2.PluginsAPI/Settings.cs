using System;

namespace Torch2.PluginsAPI
{
    /// <summary>
    /// A setting that the website shows and saves for each server. Put it on the properties of one ordinary class, and
    /// ask for that class with <see cref="ISettings{T}"/>. The property can be text, a number, true or false, or an
    /// enum. The value it starts with is the default.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingAttribute : Attribute
    {
        /// <param name="label">What people see. Say what it does instead of repeating the property's name.</param>
        public SettingAttribute(string label) => Label = label;

        public string Label { get; }

        /// <summary>A short explanation below the setting.</summary>
        public string Description { get; set; } = "";

        /// <summary>A heading that the settings with the same group share.</summary>
        public string Group { get; set; } = "";

        /// <summary>The lowest number that is allowed.</summary>
        public double Min { get; set; } = double.NaN;

        /// <summary>The highest number that is allowed.</summary>
        public double Max { get; set; } = double.NaN;

        /// <summary>It can't be left empty.</summary>
        public bool Required { get; set; }

        /// <summary>For text of more than one line.</summary>
        public bool Multiline { get; set; }

        /// <summary>For passwords and keys. The value is never sent to the website.</summary>
        public bool Secret { get; set; }

        /// <summary>The plugin only uses a change after a restart. The website then tells people.</summary>
        public bool NeedsRestart { get; set; }
    }

    /// <summary>The plugin's settings on this server.</summary>
    public interface ISettings<T> where T : class, new()
    {
        /// <summary>The current settings. A change on the website puts a new object here.</summary>
        T Value { get; }

        /// <summary>Someone changed the settings on the website. Can run on any thread.</summary>
        event Action<T> Changed;

        /// <summary>Saves changes that the plugin itself made to <see cref="Value"/>.</summary>
        void Save();
    }
}

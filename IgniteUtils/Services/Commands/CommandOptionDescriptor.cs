#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace InstanceUtils.Services.Commands
{
    public class CommandOptionDescriptor
    {
        public string Name { get; set; }
        public string ArgName { get; set; }

        /// <summary>How the option is typed on the command line. Names may be declared with or without the dashes.</summary>
        public string CliName => "--" + Name.TrimStart('-');

        public string Description { get; set; }
        public object? DefaultValue { get; set; }
        public Type OptionType { get; set; }

        public CommandOptionDescriptor(string name, string argumentName, string description, Type optionType, object? defaultValue = null)
        {
            Name = name;
            ArgName = argumentName;
            Description = description;
            OptionType = optionType;
            DefaultValue = defaultValue;
        }

        // Consider DBNull.Value as "no default". If DefaultValue is null that means
        // the parameter had an explicit default of null and should be treated as having a default.
        public bool HasDefaultValue => DefaultValue != DBNull.Value;
    }
}

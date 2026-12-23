using System;

namespace Torch2.PluginsAPI
{
    /// <summary>
    /// A class with commands. They work in the game's chat, such as <c>!votes top</c>, and in the server's console without
    /// the exclamation mark. A new object is made for each command, with a constructor like <see cref="ServerPlugin"/>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class CommandsAttribute : Attribute
    {
        /// <param name="name">The first word of all these commands.</param>
        /// <param name="description">Shown in the help.</param>
        public CommandsAttribute(string name, string description = "")
        {
            Name = name;
            Description = description;
        }

        public string Name { get; }
        public string Description { get; }
    }

    /// <summary>
    /// A command. The method's parameters are what comes after its name: text, numbers, true or false, enums, or a
    /// <see cref="Player"/> who is online. Text as the last parameter takes the rest of the line. Parameters with a
    /// default value can be left out. An <see cref="ICommandCaller"/> parameter gets whoever typed it. Text that the
    /// method returns is the answer. Runs on the game's thread.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class CommandAttribute : Attribute
    {
        /// <param name="name">The second word. Empty for a command that is only the first word.</param>
        /// <param name="description">Shown in the help.</param>
        public CommandAttribute(string name, string description = "")
        {
            Name = name;
            Description = description;
        }

        public string Name { get; }
        public string Description { get; }

        /// <summary>The lowest rank that may use it in the game's chat. Only admins, unless you change it.</summary>
        public PlayerRank Rank { get; set; } = PlayerRank.Admin;
    }

    /// <summary>Whoever typed a command.</summary>
    public interface ICommandCaller
    {
        /// <summary>The player who typed it in the game, or null for the server's console.</summary>
        Player? Player { get; }

        /// <summary>Sends an answer. Can be used more than once, but only until the command is done.</summary>
        void Respond(string message);
    }

    /// <summary>Watches the commands of every plugin.</summary>
    public interface ICommands
    {
        /// <summary>A command is about to run. Handlers can stop it.</summary>
        event Action<CommandRun> Running;

        /// <summary>A command has run, or failed.</summary>
        event Action<CommandRun> Finished;

        /// <summary>
        /// A player typed something that looks like a command, but no plugin has it. Set
        /// <see cref="CommandRun.Handled"/> to answer it yourself.
        /// </summary>
        event Action<CommandRun> Unknown;
    }

    public sealed class CommandRun
    {
        public CommandRun(string text, ICommandCaller caller)
        {
            Text = text;
            Caller = caller;
        }

        /// <summary>The whole command, without the exclamation mark.</summary>
        public string Text { get; }

        public ICommandCaller Caller { get; }

        /// <summary>Set by a <see cref="ICommands.Running"/> handler to stop the command. The text is the answer.</summary>
        public string? Refusal { get; set; }

        /// <summary>Set by an <see cref="ICommands.Unknown"/> handler that took care of the command.</summary>
        public bool Handled { get; set; }

        /// <summary>Why the command failed, for <see cref="ICommands.Finished"/>.</summary>
        public Exception? Error { get; set; }
    }
}

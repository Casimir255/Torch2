using System;
using System.Threading.Tasks;

namespace Torch2.PluginsAPI
{
    /// <summary>
    /// The start of a plugin. A plugin has at most one class that derives from this. Its constructor can ask for
    /// anything in this library, such as <see cref="ILog"/>, <see cref="IChat"/> or <see cref="ISettings{T}"/>, and for
    /// the plugin's own classes that have <see cref="PluginServiceAttribute"/>.
    /// </summary>
    public abstract class ServerPlugin
    {
        /// <summary>
        /// Runs before the game itself is started, which waits until this is done. The place for patches and for
        /// getting files the game needs. A plugin that throws here isn't used.
        /// </summary>
        protected internal virtual Task StartingAsync() => Task.CompletedTask;

        /// <summary>The world has loaded. Runs on the game's thread.</summary>
        protected internal virtual void WorldLoaded() { }

        /// <summary>The world was saved to disk. Can run on any thread.</summary>
        protected internal virtual void WorldSaved() { }

        /// <summary>
        /// The world is about to close, and is still complete. Runs on the game's thread. Afterwards the plugin and
        /// its services are disposed when they are <see cref="IDisposable"/>.
        /// </summary>
        protected internal virtual void WorldClosing() { }
    }

    /// <summary>Makes one shared object of a class, which the plugin's other classes can ask for in their constructors.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PluginServiceAttribute : Attribute
    {
        /// <summary>The type to ask for, such as an interface. The class itself when nothing is given.</summary>
        public Type? As { get; set; }

        /// <summary>Lets plugins that depend on this one ask for the object as well.</summary>
        public bool Shared { get; set; }
    }

    /// <summary>An error whose message is meant for whoever caused it, such as the player who typed a command.</summary>
    public class PluginException : Exception
    {
        public PluginException(string message) : base(message) { }
    }

    /// <summary>What the plugin's package says about it, and where its files are.</summary>
    public interface IPluginInfo
    {
        string Id { get; }
        string Name { get; }
        string Version { get; }

        /// <summary>The plugin's own folder on this server. Everything it stores belongs here.</summary>
        string DataFolder { get; }

        /// <summary>The unpacked package. Other servers use the same files, so never write to it.</summary>
        string PackageFolder { get; }
    }

    /// <summary>Writes to the server's console, with the plugin's name.</summary>
    public interface ILog
    {
        void Debug(string message);
        void Info(string message);
        void Warn(string message, Exception? exception = null);
        void Error(string message, Exception? exception = null);
    }

    /// <summary>The server the plugin runs on.</summary>
    public interface IServer
    {
        /// <summary>Never changes, not even when the server gets another name.</summary>
        string Id { get; }

        string Name { get; }

        /// <summary>The name of the world that is loaded, or that will load.</summary>
        string World { get; }

        /// <summary>The folder with everything that belongs to this server.</summary>
        string DataFolder { get; }

        /// <summary>True from the moment the world has loaded until it closes.</summary>
        bool IsRunning { get; }

        /// <summary>
        /// Runs something on the game's thread. Most of the game can only be used from there. Runs it at once when
        /// this already is that thread, and fails when the game isn't running.
        /// </summary>
        Task RunOnGameThreadAsync(Action action);

        /// <summary>Like <see cref="RunOnGameThreadAsync(Action)"/>, and returns what the function returns.</summary>
        Task<T> RunOnGameThreadAsync<T>(Func<T> function);

        /// <summary>Asks for the server to be stopped and started again. It doesn't count as a crash.</summary>
        Task RestartAsync(string reason);
    }

    /// <summary>Talks with the plugin's own part of the website.</summary>
    public interface IWebsite
    {
        /// <summary>Sends something to everyone who has one of the plugin's own pages open for this server.</summary>
        void Publish(string name, object? payload = null);

        /// <summary>Answers a call from the plugin's part of the website, for people who have "Use plugin pages".</summary>
        void OnCall<TRequest, TAnswer>(string name, Func<TRequest, Task<TAnswer>> answer);

        /// <summary>Answers a call from the plugin's part of the website, for people who have a permission from plugin.json.</summary>
        void OnCall<TRequest, TAnswer>(string name, string permission, Func<TRequest, IWebsiteUser, Task<TAnswer>> answer);
    }
}

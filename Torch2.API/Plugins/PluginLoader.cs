using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

namespace Torch2.API.Plugins
{
    /// <summary>
    /// Runs the plugins of another <see cref="IPluginFormat"/> on a server. It is in a DLL whose name ends in
    /// .Loader.dll, in the folder Loaders/{format} beside the server's program. Servers without such plugins never load it.
    /// </summary>
    public interface IPluginLoader
    {
        /// <summary>True when it calls <see cref="IPluginLoaderHost.ChatReceived"/>, so the server doesn't watch the chat itself.</summary>
        bool ReadsChat { get; }

        /// <summary>
        /// Loads the plugins before the game is created. Sets <see cref="PluginToLoad.Problem"/> on those that don't work.
        /// </summary>
        /// <param name="plugins">Their <see cref="PluginToLoad.Assembly"/> is the plugin's zip.</param>
        Task StartAsync(IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins);

        /// <summary>The game's settings are ready and the game is created next. Can change them, and take as long as it needs.</summary>
        Task GameStartingAsync();

        /// <summary>Runs a command from the console that the server itself doesn't know. Returns null when it doesn't know it either.</summary>
        Task<string?> RunConsoleCommandAsync(string command);

        /// <summary>The world is gone, and the server is about to exit.</summary>
        void Close();
    }

    /// <summary>What the server does for an <see cref="IPluginLoader"/>.</summary>
    public interface IPluginLoaderHost
    {
        string ServerName { get; }

        /// <summary>The folder for everything that belongs to this server.</summary>
        string DataFolder { get; }

        /// <summary>Adds a way to find libraries, which is asked before the server looks itself. It returns null for those it doesn't know.</summary>
        void AddResolver(Func<AssemblyName, Assembly?> resolver);

        /// <summary>Shows what the server is waiting for.</summary>
        void ShowProgress(string message);

        /// <summary>Shows a message from the game's chat to the server's other plugins. Has to be called on the game's thread.</summary>
        /// <returns>True when nobody else should get it.</returns>
        bool ChatReceived(ulong steamId, string text, string channel);

        /// <summary>Asks for a clean stop and a new start. The answer comes before the server stops.</summary>
        Task RestartAsync();

        /// <summary>Asks for a clean stop.</summary>
        void Stop();
    }
}

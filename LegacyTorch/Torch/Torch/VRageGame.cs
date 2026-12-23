// Changed for Torch2: the server creates and runs the game. This only keeps what plugins use.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Torch.API;
using Torch.Utils;
using VRage.Plugins;

namespace Torch
{
    public class VRageGame
    {
#pragma warning disable 649
        [ReflectedGetter(Name = "m_plugins", Type = typeof(MyPlugins))]
        private static readonly Func<List<IPlugin>> _getVRagePluginList;
#pragma warning restore 649

        private readonly TorchBase _torch;
        private readonly object _sync = new object();
        private GameState _state = GameState.Stopped;

        public enum GameState
        {
            Creating,
            Stopped,
            Running,
            Destroyed
        }

        internal VRageGame(TorchBase torch)
        {
            _torch = torch;
        }

        internal void StateChange(GameState s)
        {
            lock (_sync)
            {
                _state = s;
                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>
        /// Signals the game to stop itself.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void SignalStop()
        {
            Torch2Host.Stop();
        }

        /// <summary>
        /// The server creates the game as soon as this returns. Plugins patch it to wait for something.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void SignalStart()
        {
            // Hook into the VRage plugin system for updates.
            if (!_getVRagePluginList().Contains(_torch))
                _getVRagePluginList().Add(_torch);
            StateChange(GameState.Running);
        }

        /// <summary>
        /// Waits for the game to transition to the given state
        /// </summary>
        /// <param name="state">State to transition to</param>
        /// <param name="timeout">Timeout</param>
        /// <returns></returns>
        public bool WaitFor(GameState state, TimeSpan? timeout = null)
        {
            var end = timeout.HasValue ? DateTime.UtcNow + timeout.Value : (DateTime?)null;
            lock (_sync)
            {
                while (_state != state)
                {
                    if (!end.HasValue)
                        Monitor.Wait(_sync);
                    else if (end.Value <= DateTime.UtcNow || !Monitor.Wait(_sync, end.Value - DateTime.UtcNow))
                        return _state == state;
                }

                return true;
            }
        }
    }
}

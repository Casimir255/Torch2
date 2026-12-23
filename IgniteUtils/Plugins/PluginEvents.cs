#nullable enable
using System;
using Torch2.PluginsAPI;

namespace InstanceUtils.Plugins
{
    internal static class PluginEvents
    {
        /// <summary>Calls every handler, also when one of them fails.</summary>
        public static void RaiseEach<T>(this T? handlers, ILog log, Action<T> call) where T : Delegate
        {
            if (handlers == null)
                return;

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    call((T)handler);
                }
                catch (Exception ex)
                {
                    log.Error($"An error in {handler.Method.DeclaringType?.Name}.{handler.Method.Name}", ex);
                }
            }
        }
    }
}

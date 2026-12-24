using System.Text.Json;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteWebUI.Components.Shared;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Plugins;
using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.PluginPages;

/// <summary>The base of a page that a plugin's website part has for each server.</summary>
public abstract class PluginPageBase : RefreshingComponent
{
    private bool _listening;

    /// <summary>The server that the page is about.</summary>
    [Parameter] public TorchInstance Server { get; set; } = default!;

    [Parameter] public string PluginId { get; set; } = default!;

    [Inject] private PluginLink Link { get; set; } = default!;
    [Inject] private MyAccess Access { get; set; } = default!;

    /// <summary>
    /// Asks the plugin on the server, which answers with IWebsite.OnCall. The names have to be the same. Throws a
    /// <see cref="PluginCallException"/> with a message for the user when the server is off or the plugin refuses.
    /// </summary>
    protected async Task<T?> CallAsync<T>(string name, object? payload = null)
    {
        var answer = await Link.CallAsync(Access.Caller, Server, PluginId, name, payload);
        return answer is { } json ? json.Deserialize<T>(MachineProtocol.JsonOptions) : default;
    }

    /// <summary>Whether the visitor's roles allow one of the permissions in plugin.json on this server.</summary>
    protected bool Can(string permission) => Access.Can(PermissionCatalog.IdOf(PluginId, permission), Server);

    /// <summary>
    /// The plugin on this server used IWebsite.Publish. Can run on any thread, so call <see cref="RefreshingComponent.Refresh"/>
    /// when something new should show.
    /// </summary>
    protected virtual void OnMessage(string name, JsonElement payload)
    {
    }

    public override Task SetParametersAsync(ParameterView parameters)
    {
        // Here instead of in OnInitialized, so pages can have their own without calling this one.
        var result = base.SetParametersAsync(parameters);
        if (!_listening)
        {
            _listening = true;
            Link.Received += OnReceived;
            OnRemoved(() => Link.Received -= OnReceived);
        }

        return result;
    }

    private void OnReceived(string instanceId, PluginMessage message)
    {
        if (instanceId == Server.InstanceID && message.PluginId == PluginId)
            OnMessage(message.Name, message.Payload);
    }
}

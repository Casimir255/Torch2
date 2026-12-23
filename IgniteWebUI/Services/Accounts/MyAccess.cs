using IgniteWebUI.Models;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;

namespace IgniteWebUI.Services.Accounts;

/// <summary>What the person who looks at the page may see and do. Pages only use it to decide what to show and who asks.</summary>
public sealed class MyAccess : IDisposable
{
    private readonly AuthenticationStateProvider _login;
    private readonly AccessService _access;
    private readonly InstanceManager _servers;
    private readonly HistoryService _history;
    private readonly ISnackbar _messages;
    private Caller _caller = Caller.Nobody;
    private Preview? _preview;

    public MyAccess(AuthenticationStateProvider login, AccessService access, InstanceManager servers, HistoryService history, ISnackbar messages)
    {
        _login = login;
        _access = access;
        _servers = servers;
        _history = history;
        _messages = messages;
        login.AuthenticationStateChanged += OnLoginChanged;
        access.Changed += OnRulesChanged;
        Use(login.GetAuthenticationStateAsync());
        Version = access.Describe(Caller);
    }

    /// <summary>Raised when the answers for this person changed, so not when others got another role. It can run on any thread.</summary>
    public event Action? Changed;

    public Caller Caller => _preview == null ? _caller : _caller with { Preview = _preview };

    public Preview? Preview => _preview;

    /// <summary>Different after each change of the answers. Use it as the key of something that has to start anew then.</summary>
    public string Version { get; private set; }

    /// <summary>The servers that this person may see.</summary>
    public IEnumerable<TorchInstance> Servers => _servers.ActiveInstances.Values.Where(CanView);

    public bool Can(string permission, string? serverId = null) => _access.Can(Caller, permission, serverId);

    public bool Can(string permission, TorchInstance? server) => server != null && _access.Can(Caller, permission, server.InstanceID);

    public bool CanView(TorchInstance server) => Can(Permissions.ViewServer, server);

    /// <summary>Whether this person may use something of a plugin that needs one of its own permissions, or "Use plugin pages" when it names none.</summary>
    public bool CanInPlugin(string pluginId, string permission, TorchInstance server) =>
        Can(permission.Length == 0 ? Permissions.UsePluginPages : PermissionCatalog.IdOf(pluginId, permission), server);

    /// <summary>Whether this person may do something on at least one server, or on the website when it is about that.</summary>
    public bool CanAnywhere(string permission) =>
        Permissions.IsOnServers(permission) ? _servers.ActiveInstances.Values.Any(s => Can(permission, s)) : Can(permission);

    /// <summary>Whether this person may open a page, on a server when it is the page of one.</summary>
    public bool MayOpen(Type page, TorchInstance? server = null)
    {
        var needs = NeedsAttribute.Of(page);
        return server == null
            ? needs.Count == 0 || needs.Any(CanAnywhere)
            : CanView(server) && (needs.Count == 0 || needs.Any(p => Can(p, server)));
    }

    /// <summary>False when the website has nothing to show to this person.</summary>
    public bool HasAnything => Servers.Any() || Permissions.All.Any(p => !p.OnServers && Can(p.Id));

    /// <summary>False when nobody gave this person a role yet.</summary>
    public bool HasRole => _access.HasRole(Caller);

    /// <summary>Who to ask for a role, for use in a sentence.</summary>
    public string WhoCanHelp => _access.Rules.People.Values.FirstOrDefault(p => p.IsOwner) is { } owner && owner.Id != Caller.UserId ? owner.Name : "The owner";

    /// <summary>Why this person can't change something, or null.</summary>
    public string? Refuse(string permission, string? serverId = null) => _access.Refuse(Caller, permission, serverId);

    /// <summary>For changing something about the website itself. Tells this person when they can't, and returns false then.</summary>
    public bool Check(string permission, string? serverId = null)
    {
        if (Refuse(permission, serverId) is not { } problem)
            return true;
        _messages.Add(problem, Severity.Error);
        return false;
    }

    /// <summary>Adds to the history that this person did something, such as "changed the theme".</summary>
    public Task RememberAsync(string done, string serverId = "") => _history.AddAsync(_caller, done, serverId);

    /// <summary>Shows the website the way somebody else sees it, until it is called with null.</summary>
    public void Show(Preview? preview)
    {
        _preview = preview;
        Update();
    }

    public void Dispose()
    {
        _login.AuthenticationStateChanged -= OnLoginChanged;
        _access.Changed -= OnRulesChanged;
    }

    private void OnRulesChanged() => Update();

    private void Update()
    {
        var version = _access.Describe(Caller);
        if (version == Version)
            return;
        Version = version;
        Changed?.Invoke();
    }

    private void OnLoginChanged(Task<AuthenticationState> state)
    {
        Use(state);
        Update();
    }

    // On the pages of this website the answer is always there already. Until it is, nobody is signed in.
    private void Use(Task<AuthenticationState> state)
    {
        if (state.IsCompletedSuccessfully)
        {
            _caller = AccessService.CallerOf(state.Result.User);
            return;
        }

        _caller = Caller.Nobody;
        _ = LaterAsync();

        async Task LaterAsync()
        {
            _caller = AccessService.CallerOf((await state).User);
            Update();
        }
    }
}

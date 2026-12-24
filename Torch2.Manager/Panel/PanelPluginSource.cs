using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.Plugins;

namespace Torch2.Manager.Panel;

/// <summary>Downloads plugin packages from the website, signed in with this machine's key.</summary>
public sealed class PanelPluginSource(PanelIdentitySource identities) : IPluginSource
{
    public async Task DownloadAsync(string id, string version, string file, CancellationToken ct)
    {
        if (identities.Identity is not { } identity)
            throw new GameOperationException("This machine isn't linked to a website, so it can't download plugins.");

        using var client = new HttpClient(PanelIdentity.ConfigureHandler(new HttpClientHandler(), identity.CertificateFingerprint));
        client.DefaultRequestHeaders.Authorization = new("Bearer", $"{identity.MachineId}.{identity.Key}");
        using var response = await client.GetAsync(
            new Uri(new Uri(identity.PanelUrl), MachineProtocol.PluginPath(id, version)), HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new GameOperationException("The website doesn't have this version any more.");
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > PluginPackage.MaxBytes)
            throw new GameOperationException("The package is too large.");

        await using var target = File.Create(file);
        await response.Content.CopyToAsync(target, ct);
    }
}

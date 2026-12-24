using Torch2.API.Models.SE1;
using Torch2.Manager.Games.SE1;
using Torch2.Manager.Servers;
using Torch2.Manager.Steam;
using Microsoft.Extensions.Logging.Abstractions;

namespace Torch2.Manager.Tests;

public sealed class SE1ModStoreTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly TestEnvironment _env = new();
    private readonly FakeWorkshop _workshop = new();
    private readonly SE1ModStore _store;

    public SE1ModStoreTests() =>
        _store = new SE1ModStore(_env.Config, _workshop, _env.Store, NullLogger<SE1ModStore>.Instance);

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    [Fact]
    public async Task ServersThatStartTogether_ShareOneDownload()
    {
        _workshop.Published = new() { [1] = 100, [2] = 200 };
        var one = await _env.CreateAsync(port: 1001, name: "One");
        var two = await _env.CreateAsync(port: 1002, name: "Two");

        var results = await Task.WhenAll(new[] { one, two }.Select(s => Get(s, (1, 100), (2, 200))));

        Assert.Equal([1UL, 2UL], _workshop.Asked);
        Assert.Equal(results[0].OrderBy(f => f.Key), results[1].OrderBy(f => f.Key));
        Assert.Equal("mod 1 version 100", File.ReadAllText(Path.Combine(results[0][1], "Data", "mod.txt")));
    }

    [Fact]
    public async Task NewVersion_LeavesTheFilesOfARunningServerAlone()
    {
        _workshop.Published = new() { [1] = 100 };
        var one = await _env.CreateAsync(port: 1001, name: "One");
        var two = await _env.CreateAsync(port: 1002, name: "Two");
        var old = (await Get(one, (1, 100)))[1];
        await Get(two, (1, 100));

        _workshop.Published[1] = 150;
        var updated = (await Get(two, (1, 150)))[1];
        Assert.NotEqual(old, updated);
        Assert.True(Directory.Exists(old));

        // Nobody needs the old one after the first server has loaded the new one as well.
        Assert.Equal(updated, (await Get(one, (1, 150)))[1]);
        Assert.False(Directory.Exists(old));
        Assert.Equal([1UL, 1UL], _workshop.Asked);
    }

    [Fact]
    public async Task DeletedServer_DoesNotKeepOldVersions()
    {
        _workshop.Published = new() { [1] = 100 };
        var one = await _env.CreateAsync(port: 1001, name: "One");
        var two = await _env.CreateAsync(port: 1002, name: "Two");
        var old = (await Get(one, (1, 100)))[1];
        await _env.Supervisor.DeleteAsync(one.Definition.Id);

        _workshop.Published[1] = 150;
        await Get(two, (1, 150));
        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public async Task RefusedMod_IsTriedAgainAndLeftOut()
    {
        _workshop.Published = new() { [1] = 100 };
        var server = await _env.CreateAsync();

        Assert.Equal([1UL], (await Get(server, (1, 100), (2, 200))).Keys);
        Assert.Equal([1UL, 2UL, 2UL], _workshop.Asked);
    }

    [Fact]
    public async Task PackedMod_GivesThePathOfItsFile()
    {
        _workshop.Published = new() { [1] = 100 };
        _workshop.Packed = true;
        var server = await _env.CreateAsync();

        var path = (await Get(server, (1, 100)))[1];
        Assert.EndsWith("_legacy.bin", path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ReadVersions_OnlyReadsInstalledItems()
    {
        const string record = """
            "AppWorkshop"
            {
            	"appid"		"244850"
            	"WorkshopItemsInstalled"
            	{
            		"316190120"
            		{
            			"size"		"1240432"
            			"timeupdated"		"1551384257"
            			"manifest"		"8482134122803779545"
            		}
            	}
            	"WorkshopItemDetails"
            	{
            		"5"
            		{
            			"manifest"		"-1"
            			"timeupdated"		"7"
            		}
            	}
            }
            """;
        Assert.Equal(new Dictionary<ulong, long> { [316190120] = 1551384257 }, SE1ModStore.ReadVersions(record));
    }

    private async Task<Dictionary<ulong, string>> Get(ManagedServer server, params (ulong Id, long Updated)[] mods)
    {
        var wanted = mods.Select(m => new ModVersion { Id = m.Id, Updated = m.Updated }).ToList();
        var files = await _store.GetAsync(server.Definition.Id, wanted, new Progress<string>(), null, Ct);
        return files.ToDictionary(f => f.Id, f => f.Path);
    }

    private sealed class FakeWorkshop : IWorkshop
    {
        public Dictionary<ulong, long> Published { get; set; } = [];
        public bool Packed { get; set; }
        public List<ulong> Asked { get; } = [];

        public async Task DownloadItemsAsync(
            int appId, IReadOnlyCollection<ulong> items, string folder, Action<string> output, CancellationToken ct)
        {
            Asked.AddRange(items);
            await Task.Delay(50, ct);
            var workshop = Path.Combine(folder, "steamapps", "workshop");
            var installed = "";
            foreach (var id in items.Where(Published.ContainsKey))
            {
                var content = Path.Combine(workshop, "content", appId.ToString(), id.ToString());
                Directory.CreateDirectory(Path.Combine(content, "Data"));
                File.WriteAllText(Path.Combine(content, Packed ? "123_legacy.bin" : "Data/mod.txt"), $"mod {id} version {Published[id]}");
                installed += $"\"{id}\" {{ \"size\" \"1\" \"timeupdated\" \"{Published[id]}\" }}\n";
            }

            Directory.CreateDirectory(workshop);
            File.WriteAllText(Path.Combine(workshop, $"appworkshop_{appId}.acf"), $"\"WorkshopItemsInstalled\" {{ {installed} }}");
        }
    }
}

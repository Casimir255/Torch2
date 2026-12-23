using IgniteAPI.Games;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Models.DTOs;
using IgniteWebUI.Services.Accounts;

namespace IgniteWebUI.Services.ModServices;

/// <summary>The mod lists for the person who looks at the page. Changing them needs a permission and goes into the history.</summary>
public class GuardedModsService(ModsService lists, MyAccess access) : IModsService
{
    public Task<List<ModListDto>> GetAllModListsAsync() => lists.GetAllModListsAsync();

    public Task<ModListDto> GetModListByIdAsync(int id) => lists.GetModListByIdAsync(id);

    public Task<ModListDto> GetModListByNameAsync(string name) => lists.GetModListByNameAsync(name);

    public async Task<ModListDto> CreateModListAsync(CreateModListRequest request)
    {
        Check();
        var list = await lists.CreateModListAsync(request);
        await access.RememberAsync($"created the mod list {list.Name}");
        return list;
    }

    public async Task<bool> DeleteModListAsync(int id)
    {
        Check();
        var name = await NameAsync(id);
        var done = await lists.DeleteModListAsync(id);
        if (done)
            await access.RememberAsync($"deleted the mod list {name}");
        return done;
    }

    public async Task<bool> UpdateModListAsync(int id, CreateModListRequest request)
    {
        Check();
        var name = await NameAsync(id);
        var done = await lists.UpdateModListAsync(id, request);
        if (done)
            await access.RememberAsync(name == request.Name.Trim() ? $"changed the description of the mod list {name}" : $"renamed the mod list {name} to {request.Name.Trim()}");
        return done;
    }

    public Task<bool> RefreshSteamMetadataAsync(int modListId)
    {
        Check();
        return lists.RefreshSteamMetadataAsync(modListId);
    }

    public async Task<ModListDto> DuplicateAsync(int id, string name, string description = "")
    {
        Check();
        var list = await lists.DuplicateAsync(id, name, description);
        await access.RememberAsync($"created the mod list {list.Name}");
        return list;
    }

    public async Task<ModListDto> CreateFromModsAsync(string name, IReadOnlyList<ModReference> mods)
    {
        Check();
        var list = await lists.CreateFromModsAsync(name, mods);
        await access.RememberAsync($"created the mod list {list.Name}");
        return list;
    }

    public async Task<int> MergeIntoAsync(int targetId, IReadOnlyList<int> sourceIds)
    {
        Check();
        var added = await lists.MergeIntoAsync(targetId, sourceIds);
        await RememberAddedAsync(added, targetId);
        return added;
    }

    public async Task<int> CopyModsAsync(IReadOnlyCollection<int> modIds, int targetId)
    {
        Check();
        var added = await lists.CopyModsAsync(modIds, targetId);
        await RememberAddedAsync(added, targetId);
        return added;
    }

    public async Task<AddModsResult> AddFromTextAsync(int modListId, string text, string source = ModSources.SteamWorkshop)
    {
        if (access.Refuse(Permissions.ManageModLists) is { } problem)
            return new AddModsResult { Problems = [problem] };
        var result = await lists.AddFromTextAsync(modListId, text, source);
        await RememberAddedAsync(result.Added, modListId);
        return result;
    }

    public async Task RemoveModsAsync(IReadOnlyCollection<int> modIds)
    {
        Check();
        var names = (await lists.GetAllModListsAsync()).Where(l => l.Mods.Any(m => modIds.Contains(m.Id))).Select(l => l.Name).ToList();
        await lists.RemoveModsAsync(modIds);
        await access.RememberAsync($"removed {Mods(modIds.Count)} from the mod list {string.Join(", ", names)}");
    }

    public Task MoveModAsync(int modId, int steps)
    {
        Check();
        return lists.MoveModAsync(modId, steps);
    }

    // The pages don't offer what somebody can't do, so this is only for a page that was open while that changed.
    private void Check()
    {
        if (access.Refuse(Permissions.ManageModLists) is { } problem)
            throw new InvalidOperationException(problem);
    }

    private async Task RememberAddedAsync(int count, int listId)
    {
        if (count > 0)
            await access.RememberAsync($"added {Mods(count)} to the mod list {await NameAsync(listId)}");
    }

    private async Task<string> NameAsync(int id) => (await lists.GetAllModListsAsync()).FirstOrDefault(l => l.Id == id)?.Name ?? "that is gone";

    private static string Mods(int count) => count == 1 ? "1 mod" : $"{count} mods";
}

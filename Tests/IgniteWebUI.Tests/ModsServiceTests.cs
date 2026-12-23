using IgniteAPI.Games;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Models.DTOs;
using IgniteWebUI.Services.ModServices;
using IgniteWebUI.Services.SQL;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>
/// Tests for <see cref="ModsService"/> — CRUD operations on mod lists and mods
/// using an in-memory SQLite database.
/// </summary>
public class ModsServiceTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _dbContext;
    private readonly ModsService _sut;
    private readonly FakeSteamService _steam = new();

    public ModsServiceTests(ITestOutputHelper output)
    {
        _output = output;

        // Use a shared in-memory SQLite database
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new AppDbContext(options);
        _dbContext.Database.EnsureCreated();

        _sut = new ModsService(_dbContext, _steam);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
    }

    /// <summary>Stub that avoids real HTTP calls to Steam.</summary>
    private class FakeSteamService : ISteamService
    {
        public Dictionary<string, SteamPublishedFileDetails> Details { get; } = [];
        public Dictionary<string, List<string>> Collections { get; } = [];
        public bool IsOffline { get; set; }

        public Task<Dictionary<string, SteamPublishedFileDetails>> GetPublishedFileDetailsAsync(params string[] publishedFileIds)
            => Task.FromResult(Details);

        public Task<Dictionary<string, List<string>>> GetCollectionsAsync(params string[] ids)
            => IsOffline ? throw new HttpRequestException() : Task.FromResult(Collections);
    }

    private async Task<int> ListAsync(string name, params string[] mods) =>
        (await _sut.CreateFromModsAsync(name, [.. mods.Select(m => new ModReference { Id = m })])).Id;

    private async Task<string> ModsAsync(int list) =>
        string.Join(" ", (await _sut.GetModListByIdAsync(list)).Mods.Select(m => m.ModId));

    [Fact]
    public async Task Duplicate_IsIndependentOfTheOriginal()
    {
        var original = await ListAsync("Original", "1", "2", "3");
        var copy = (await _sut.DuplicateAsync(original, "Copy", "Mine")).Id;

        await _sut.RemoveModsAsync([(await _sut.GetModListByIdAsync(copy)).Mods[0].Id]);

        Assert.Equal("1 2 3", await ModsAsync(original));
        Assert.Equal("2 3", await ModsAsync(copy));
    }

    [Fact]
    public async Task Merge_AddsOnlyMissingModsAndKeepsTheSources()
    {
        var target = await ListAsync("Target", "1", "2");
        var second = await ListAsync("Second", "3", "2");
        var third = await ListAsync("Third", "3", "4");

        Assert.Equal(2, await _sut.MergeIntoAsync(target, [second, third, target]));
        Assert.Equal("1 2 3 4", await ModsAsync(target));
        Assert.Equal("3 2", await ModsAsync(second));
    }

    [Fact]
    public async Task CopyMods_CountsOnlyTheNewOnes()
    {
        var from = await ListAsync("From", "1", "2", "3");
        var to = await ListAsync("To", "3");
        var ids = (await _sut.GetModListByIdAsync(from)).Mods.Skip(1).Select(m => m.Id).ToList();

        Assert.Equal(1, await _sut.CopyModsAsync(ids, to));
        Assert.Equal("3 2", await ModsAsync(to));
    }

    [Fact]
    public async Task MoveMod_ChangesTheOrderAndStopsAtTheEnds()
    {
        var list = await ListAsync("List", "1", "2", "3");
        var last = (await _sut.GetModListByIdAsync(list)).Mods[2].Id;

        await _sut.MoveModAsync(last, -1);
        Assert.Equal("1 3 2", await ModsAsync(list));
        await _sut.MoveModAsync(last, -5);
        Assert.Equal("3 1 2", await ModsAsync(list));
    }

    [Fact]
    public async Task Names_AreUniqueInAnyCase()
    {
        var first = await ListAsync("First");
        var second = await ListAsync("Second");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.DuplicateAsync(first, "SECOND"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.UpdateModListAsync(second, new() { Name = " first " }));
        Assert.True(await _sut.UpdateModListAsync(first, new() { Name = "FIRST" }));
    }

    [Fact]
    public async Task AddFromText_ReadsLinksIdsAndCollections()
    {
        _steam.Collections["900"] = ["11", "12"];
        foreach (var id in new[] { "10", "11", "12" })
            _steam.Details[id] = new() { PublishedFileId = id, Result = 1, Title = "Mod " + id };
        _steam.Details["13"] = new() { PublishedFileId = "13", Result = 1, Title = "Ship", Tags = [new() { Tag = "blueprint" }] };
        var list = await ListAsync("List", "11");

        var result = await _sut.AddFromTextAsync(list, "https://steamcommunity.com/sharedfiles/filedetails/?id=10&searchtext=x\n900, 13 14 nonsense");

        Assert.Equal((2, 1, 3), (result.Added, result.Duplicates, result.Problems.Count));
        Assert.Equal("11 10 12", await ModsAsync(list));
        Assert.Equal("Mod 10", (await _sut.GetModListByIdAsync(list)).Mods[1].DisplayName);
    }

    [Fact]
    public async Task AddFromText_AddsNothingWhenSteamCannotCheck()
    {
        _steam.IsOffline = true;
        var list = await ListAsync("List");
        var result = await _sut.AddFromTextAsync(list, "10");
        Assert.Equal(0, result.Added);
        Assert.Single(result.Problems);
        Assert.Equal("", await ModsAsync(list));
    }

    [Fact]
    public async Task CreateFromMods_LeavesOutWhatServersCannotLoad() =>
        Assert.Equal("5", await ModsAsync(await ListAsync("World", "5", "LocalFolder", "5", "0")));

    /// <summary>
    /// Verifies that CreateModListAsync creates a list and returns a DTO with the correct name.
    /// </summary>
    [Fact]
    public async Task CreateModList_ReturnsDto()
    {
        var result = await _sut.CreateModListAsync(new CreateModListRequest
        {
            Name = "My Mods",
            Description = "A test mod list"
        });

        _output.WriteLine($"Created ModList: Id={result.Id}, Name={result.Name}");

        Assert.True(result.Id > 0);
        Assert.Equal("My Mods", result.Name);
        Assert.Equal("A test mod list", result.Description);
    }

    /// <summary>
    /// Verifies that GetAllModListsAsync returns all created mod lists.
    /// </summary>
    [Fact]
    public async Task GetAllModLists_ReturnsAll()
    {
        await _sut.CreateModListAsync(new CreateModListRequest { Name = "List1" });
        await _sut.CreateModListAsync(new CreateModListRequest { Name = "List2" });

        var all = await _sut.GetAllModListsAsync();

        _output.WriteLine($"Total mod lists: {all.Count}");

        Assert.Equal(2, all.Count);
    }

    /// <summary>
    /// Verifies that GetModListByIdAsync retrieves a specific list by ID.
    /// </summary>
    [Fact]
    public async Task GetModListById_ReturnsCorrectList()
    {
        var created = await _sut.CreateModListAsync(new CreateModListRequest { Name = "Target" });

        var result = await _sut.GetModListByIdAsync(created.Id);

        _output.WriteLine($"Retrieved: Id={result.Id}, Name={result.Name}");

        Assert.Equal("Target", result.Name);
    }

    /// <summary>
    /// Verifies that GetModListByIdAsync throws for a non-existent ID.
    /// </summary>
    [Fact]
    public async Task GetModListById_ThrowsForNonExistent()
    {
        _output.WriteLine("Expecting KeyNotFoundException for id 999");

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetModListByIdAsync(999));
    }

    /// <summary>
    /// Verifies that GetModListByNameAsync retrieves a list by its name.
    /// </summary>
    [Fact]
    public async Task GetModListByName_ReturnsCorrectList()
    {
        await _sut.CreateModListAsync(new CreateModListRequest { Name = "ByName" });

        var result = await _sut.GetModListByNameAsync("ByName");

        _output.WriteLine($"Found by name: {result.Name}");

        Assert.Equal("ByName", result.Name);
    }

    /// <summary>
    /// Verifies that DeleteModListAsync removes the list and returns true.
    /// </summary>
    [Fact]
    public async Task DeleteModList_RemovesList()
    {
        var created = await _sut.CreateModListAsync(new CreateModListRequest { Name = "ToDelete" });

        var deleted = await _sut.DeleteModListAsync(created.Id);

        _output.WriteLine($"Delete returned: {deleted}");

        Assert.True(deleted);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetModListByIdAsync(created.Id));
    }

    /// <summary>
    /// Verifies that DeleteModListAsync returns false for a non-existent ID.
    /// </summary>
    [Fact]
    public async Task DeleteModList_ReturnsFalse_WhenNotFound()
    {
        var result = await _sut.DeleteModListAsync(999);

        _output.WriteLine($"Delete non-existent: {result}");

        Assert.False(result);
    }

    /// <summary>
    /// Verifies that UpdateModListAsync updates the name and description.
    /// </summary>
    [Fact]
    public async Task UpdateModList_UpdatesProperties()
    {
        var created = await _sut.CreateModListAsync(new CreateModListRequest { Name = "Old", Description = "Old Desc" });

        var updated = await _sut.UpdateModListAsync(created.Id, new CreateModListRequest { Name = "New", Description = "New Desc" });

        _output.WriteLine($"Update returned: {updated}");

        Assert.True(updated);

        var result = await _sut.GetModListByIdAsync(created.Id);
        Assert.Equal("New", result.Name);
        Assert.Equal("New Desc", result.Description);
    }

    /// <summary>
    /// Verifies that AddModAsync adds a mod to a list and returns a DTO.
    /// </summary>
    [Fact]
    public async Task AddMod_AddsToList()
    {
        var list = await _sut.CreateModListAsync(new CreateModListRequest { Name = "ModList" });

        var mod = await _sut.AddModAsync(new AddModRequest
        {
            ModListId = list.Id,
            ModId = "12345",
            ModUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=12345",
            Source = "SteamWorkshop"
        });

        _output.WriteLine($"Added mod: Id={mod.Id}, ModId={mod.ModId}, Name={mod.Name}");

        Assert.Equal("12345", mod.ModId);
        Assert.Contains("12345", mod.Name);
    }

    /// <summary>
    /// Verifies that AddModAsync throws when adding a duplicate mod to the same list.
    /// </summary>
    [Fact]
    public async Task AddMod_ThrowsOnDuplicate()
    {
        var list = await _sut.CreateModListAsync(new CreateModListRequest { Name = "DupList" });

        await _sut.AddModAsync(new AddModRequest { ModListId = list.Id, ModId = "111", ModUrl = "http://test.com" });

        _output.WriteLine("Expecting InvalidOperationException for duplicate mod");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sut.AddModAsync(new AddModRequest { ModListId = list.Id, ModId = "111", ModUrl = "http://test.com" }));
    }

    /// <summary>
    /// Verifies that RemoveModAsync removes a mod and returns true.
    /// </summary>
    [Fact]
    public async Task RemoveMod_RemovesFromList()
    {
        var list = await _sut.CreateModListAsync(new CreateModListRequest { Name = "RemoveTest" });
        var mod = await _sut.AddModAsync(new AddModRequest { ModListId = list.Id, ModId = "222", ModUrl = "http://test.com" });

        var removed = await _sut.RemoveModAsync(mod.Id);

        _output.WriteLine($"Remove returned: {removed}");

        Assert.True(removed);

        var updatedList = await _sut.GetModListByIdAsync(list.Id);
        Assert.Empty(updatedList.Mods);
    }

    /// <summary>
    /// Verifies that AddModAsync throws for a non-existent mod list ID.
    /// </summary>
    [Fact]
    public async Task AddMod_ThrowsForNonExistentList()
    {
        _output.WriteLine("Expecting KeyNotFoundException for non-existent list");

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _sut.AddModAsync(new AddModRequest { ModListId = 999, ModId = "333", ModUrl = "http://test.com" }));
    }
}

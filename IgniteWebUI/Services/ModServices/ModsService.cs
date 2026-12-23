using IgniteAPI.Games;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Models.DTOs;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace IgniteWebUI.Services.ModServices
{
    public interface IModsService
    {
        Task<List<ModListDto>> GetAllModListsAsync();
        Task<ModListDto> GetModListByIdAsync(int id);
        Task<ModListDto> GetModListByNameAsync(string name);
        Task<ModListDto> CreateModListAsync(CreateModListRequest request);
        Task<bool> DeleteModListAsync(int id);
        Task<bool> UpdateModListAsync(int id, CreateModListRequest request);
        Task<ModDto> AddModAsync(AddModRequest request);
        Task<bool> RemoveModAsync(int modId);
        Task<bool> UpdateModAsync(int modId, AddModRequest request);
        Task<bool> RefreshSteamMetadataAsync(int modListId);

        /// <summary>Copies a list and its mods under a new name.</summary>
        Task<ModListDto> DuplicateAsync(int id, string name, string description = "");

        /// <summary>Makes a new list with these mods, for example the ones a world already has.</summary>
        Task<ModListDto> CreateFromModsAsync(string name, IReadOnlyList<ModReference> mods);

        /// <summary>
        /// Adds the mods of several lists to one, in the order of the lists. A mod that is already there stays where
        /// it is. The other lists don't change.
        /// </summary>
        /// <returns>How many mods were added.</returns>
        Task<int> MergeIntoAsync(int targetId, IReadOnlyList<int> sourceIds);

        /// <summary>Adds copies of some mods to the end of another list.</summary>
        /// <returns>How many mods were added. The rest were already in the list.</returns>
        Task<int> CopyModsAsync(IReadOnlyCollection<int> modIds, int targetId);

        /// <summary>
        /// Adds every Steam Workshop link or ID in the text. Collections add all their items.
        /// </summary>
        Task<AddModsResult> AddFromTextAsync(int modListId, string text, string source = ModSources.SteamWorkshop);

        Task RemoveModsAsync(IReadOnlyCollection<int> modIds);

        /// <summary>Moves a mod up (negative) or down in its list.</summary>
        Task MoveModAsync(int modId, int steps);
    }

    public class ModsService : IModsService
    {
        private readonly AppDbContext _dbContext;
        private readonly ISteamService _steamService;
        private const int MetadataCacheHours = 24; // Refresh metadata every 24 hours

        public ModsService(AppDbContext dbContext, ISteamService steamService)
        {
            _dbContext = dbContext;
            _steamService = steamService;
        }

        public async Task<List<ModListDto>> GetAllModListsAsync()
        {
            // The context lives as long as the browser tab, so tracked lists would hide changes made in another tab.
            var lists = await _dbContext.ModLists.AsNoTracking()
                .Include(ml => ml.Mods)
                .OrderByDescending(ml => ml.UpdatedAt)
                .ToListAsync();
            return lists.Select(MapToDto).ToList();
        }

        public async Task<ModListDto> GetModListByIdAsync(int id)
        {
            var modList = await _dbContext.ModLists.AsNoTracking()
                .Include(ml => ml.Mods)
                .FirstOrDefaultAsync(ml => ml.Id == id);

            if (modList == null)
                throw new KeyNotFoundException($"ModList with id {id} not found");

            return MapToDto(modList);
        }

        public async Task<ModListDto> GetModListByNameAsync(string name)
        {
            var modList = await _dbContext.ModLists.AsNoTracking()
                .Include(ml => ml.Mods)
                .FirstOrDefaultAsync(ml => ml.Name == name);

            if (modList == null)
                throw new KeyNotFoundException($"ModList with name {name} not found");

            return MapToDto(modList);
        }

        public async Task<ModListDto> CreateModListAsync(CreateModListRequest request)
        {
            var modList = new ModList
            {
                Name = await CheckNameAsync(request.Name),
                Description = request.Description?.Trim() ?? "",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _dbContext.ModLists.Add(modList);
            await _dbContext.SaveChangesAsync();

            return MapToDto(modList);
        }

        public async Task<bool> DeleteModListAsync(int id)
        {
            // With its mods, because the database refuses to remove a list that still has any.
            var modList = await FindListAsync(id);
            if (modList == null)
                return false;

            _dbContext.ModLists.Remove(modList);
            await _dbContext.SaveChangesAsync();
            return true;
        }

        public async Task<bool> UpdateModListAsync(int id, CreateModListRequest request)
        {
            var modList = await FindListAsync(id);
            if (modList == null)
                return false;

            if (modList.Name != request.Name.Trim())
                modList.Name = await CheckNameAsync(request.Name, id);
            modList.Description = request.Description?.Trim() ?? "";
            modList.UpdatedAt = DateTime.UtcNow;

            _dbContext.ModLists.Update(modList);
            await _dbContext.SaveChangesAsync();
            return true;
        }

        public async Task<ModDto> AddModAsync(AddModRequest request)
        {
            _dbContext.ChangeTracker.Clear();
            var modList = await GetListAsync(request.ModListId);

            // Check if mod with this ID already exists in the list
            if (modList.Mods.Any(m => m.ModId == request.ModId && m.Source == request.Source))
                throw new InvalidOperationException($"Mod with ID {request.ModId} already exists in this mod list");

            // Extract mod name from URL if possible
            string modName = ExtractModName(request.ModUrl) ?? $"Mod-{request.ModId}";

            var mod = new Mod
            {
                ModListId = request.ModListId,
                Name = modName,
                ModId = request.ModId,
                Url = request.ModUrl,
                Source = request.Source,
                SortOrder = NextOrder(modList),
                CreatedAt = DateTime.UtcNow
            };

            _dbContext.Mods.Add(mod);

            // Fetch and cache Steam metadata if it's a Steam mod
            if (request.Source == "SteamWorkshop")
            {
                await CacheSteamMetadataAsync(mod);
            }

            // Update the parent ModList's UpdatedAt
            modList.UpdatedAt = DateTime.UtcNow;
            _dbContext.ModLists.Update(modList);

            await _dbContext.SaveChangesAsync();

            return MapModToDto(mod);
        }

        public async Task<bool> RemoveModAsync(int modId)
        {
            var mod = await _dbContext.Mods.Include(m => m.ModList).FirstOrDefaultAsync(m => m.Id == modId);
            if (mod == null)
                return false;

            var modList = mod.ModList;
            _dbContext.Mods.Remove(mod);
            
            if (modList != null)
            {
                modList.UpdatedAt = DateTime.UtcNow;
                _dbContext.ModLists.Update(modList);
            }

            await _dbContext.SaveChangesAsync();
            return true;
        }

        public async Task<bool> UpdateModAsync(int modId, AddModRequest request)
        {
            var mod = await _dbContext.Mods.Include(m => m.ModList).FirstOrDefaultAsync(m => m.Id == modId);
            if (mod == null)
                return false;

            string modName = ExtractModName(request.ModUrl) ?? $"Mod-{request.ModId}";

            mod.Name = modName;
            mod.ModId = request.ModId;
            mod.Url = request.ModUrl;
            mod.Source = request.Source;

            _dbContext.Mods.Update(mod);
            
            if (mod.ModList != null)
            {
                mod.ModList.UpdatedAt = DateTime.UtcNow;
                _dbContext.ModLists.Update(mod.ModList);
            }

            await _dbContext.SaveChangesAsync();
            return true;
        }

        public async Task<ModListDto> DuplicateAsync(int id, string name, string description = "")
        {
            _dbContext.ChangeTracker.Clear();
            var original = await GetListAsync(id);
            var copy = new ModList { Name = await CheckNameAsync(name), Description = description.Trim() };
            foreach (var mod in InOrder(original))
                AddCopy(copy, mod);

            _dbContext.ModLists.Add(copy);
            await _dbContext.SaveChangesAsync();
            return MapToDto(copy);
        }

        public async Task<ModListDto> CreateFromModsAsync(string name, IReadOnlyList<ModReference> mods)
        {
            _dbContext.ChangeTracker.Clear();
            var list = new ModList { Name = await CheckNameAsync(name) };
            foreach (var mod in mods)
            {
                // Mods from a folder on the game's own machine have no workshop ID, and servers can't load them.
                if (ParseId(mod.Id, mod.Source) != null && !Contains(list, mod.Source, mod.Id))
                    list.Mods.Add(NewMod(list, mod.Id, mod.Source, mod.Name));
            }

            await ApplyDetailsAsync(list.Mods);
            _dbContext.ModLists.Add(list);
            await _dbContext.SaveChangesAsync();
            return MapToDto(list);
        }

        public async Task<int> MergeIntoAsync(int targetId, IReadOnlyList<int> sourceIds)
        {
            _dbContext.ChangeTracker.Clear();
            var target = await GetListAsync(targetId);
            var added = 0;
            foreach (var id in sourceIds.Where(id => id != targetId))
                added += InOrder(await GetListAsync(id)).ToList().Count(mod => AddCopy(target, mod));

            return await SaveChangedAsync(target, added);
        }

        public async Task<int> CopyModsAsync(IReadOnlyCollection<int> modIds, int targetId)
        {
            _dbContext.ChangeTracker.Clear();
            var target = await GetListAsync(targetId);
            var mods = await _dbContext.Mods.AsNoTracking().Where(m => modIds.Contains(m.Id)).OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToListAsync();
            return await SaveChangedAsync(target, mods.Count(mod => AddCopy(target, mod)));
        }

        public async Task<AddModsResult> AddFromTextAsync(int modListId, string text, string source = ModSources.SteamWorkshop)
        {
            _dbContext.ChangeTracker.Clear();
            var list = await GetListAsync(modListId);
            var result = new AddModsResult();
            var ids = new List<string>();
            foreach (var part in text.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (ParseId(part, source) is { } id)
                    ids.Add(id);
                else
                    result.Problems.Add($"'{part}' isn't a mod link or ID.");
            }

            if (source == ModSources.SteamWorkshop && ids.Count > 0)
            {
                try
                {
                    var collections = await _steamService.GetCollectionsAsync([.. ids.Distinct()]);
                    ids = [.. ids.SelectMany(id => collections.TryGetValue(id, out var items) ? items : [id])];
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    // A collection that is taken for a mod would stop the server from starting.
                    result.Problems.Add("Steam can't be reached to check these mods, so nothing was added. Try again later.");
                    return result;
                }
            }

            var added = new List<Mod>();
            foreach (var id in ids.Distinct())
            {
                if (Contains(list, source, id))
                {
                    result.Duplicates++;
                    continue;
                }

                var mod = NewMod(list, id, source);
                list.Mods.Add(mod);
                added.Add(mod);
            }

            var details = await ApplyDetailsAsync(added);
            foreach (var mod in added.Where(m => m.Source == ModSources.SteamWorkshop && details.Count > 0).ToList())
            {
                var problem = !details.TryGetValue(mod.ModId, out var found) || found.Result != 1 ? $"{mod.ModId} doesn't exist on the Steam Workshop, or isn't public."
                    : IsOtherContent(found) ? $"'{found.Title}' is a {found.Tags[0].Tag}, not a mod."
                    : null;
                if (problem == null)
                    continue;

                result.Problems.Add(problem);
                list.Mods.Remove(mod);
                added.Remove(mod);
            }

            result.Added = await SaveChangedAsync(list, added.Count);
            return result;
        }

        public async Task RemoveModsAsync(IReadOnlyCollection<int> modIds)
        {
            _dbContext.ChangeTracker.Clear();
            var mods = await _dbContext.Mods.Include(m => m.ModList).Where(m => modIds.Contains(m.Id)).ToListAsync();
            foreach (var mod in mods)
                mod.ModList.UpdatedAt = DateTime.UtcNow;
            _dbContext.Mods.RemoveRange(mods);
            await _dbContext.SaveChangesAsync();
        }

        public async Task MoveModAsync(int modId, int steps)
        {
            _dbContext.ChangeTracker.Clear();
            var listId = await _dbContext.Mods.Where(m => m.Id == modId).Select(m => m.ModListId).FirstOrDefaultAsync();
            if (await FindListAsync(listId) is not { } list)
                return;

            var mods = InOrder(list).ToList();
            var from = mods.FindIndex(m => m.Id == modId);
            var to = Math.Clamp(from + steps, 0, mods.Count - 1);
            if (from == to)
                return;

            var mod = mods[from];
            mods.RemoveAt(from);
            mods.Insert(to, mod);
            for (var i = 0; i < mods.Count; i++)
                mods[i].SortOrder = i + 1;
            await SaveChangedAsync(list, 1);
        }

        private Task<ModList?> FindListAsync(int id)
        {
            _dbContext.ChangeTracker.Clear();
            return _dbContext.ModLists.Include(l => l.Mods).FirstOrDefaultAsync(l => l.Id == id);
        }

        private async Task<ModList> GetListAsync(int id) =>
            await _dbContext.ModLists.Include(l => l.Mods).FirstOrDefaultAsync(l => l.Id == id)
            ?? throw new KeyNotFoundException($"ModList with id {id} not found");

        private async Task<int> SaveChangedAsync(ModList list, int changes)
        {
            if (changes > 0)
                list.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
            return changes;
        }

        /// <summary>Lists are opened by name and shown by name on servers, so two can't have the same one.</summary>
        private async Task<string> CheckNameAsync(string name, int? ownId = null)
        {
            name = name.Trim();
            if (name.Length is 0 or > 255)
                throw new InvalidOperationException("Enter a name of up to 255 characters.");

            var names = await _dbContext.ModLists.Where(l => l.Id != ownId).Select(l => l.Name).ToListAsync();
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"There is already a mod list called '{name}'.");
            return name;
        }

        private static IEnumerable<Mod> InOrder(ModList list) => list.Mods.OrderBy(m => m.SortOrder).ThenBy(m => m.Id);

        private static int NextOrder(ModList list) => list.Mods.Select(m => m.SortOrder).DefaultIfEmpty().Max() + 1;

        private static bool Contains(ModList list, string source, string modId) => list.Mods.Any(m => m.Source == source && m.ModId == modId);

        private static bool AddCopy(ModList list, Mod mod)
        {
            if (Contains(list, mod.Source, mod.ModId))
                return false;

            list.Mods.Add(new Mod
            {
                Name = mod.Name,
                ModId = mod.ModId,
                Url = mod.Url,
                Source = mod.Source,
                SortOrder = NextOrder(list),
                FileSize = mod.FileSize,
                PreviewUrl = mod.PreviewUrl,
                Title = mod.Title,
                Description = mod.Description,
                TimeCreated = mod.TimeCreated,
                TimeUpdated = mod.TimeUpdated,
                Subscriptions = mod.Subscriptions,
                Favorites = mod.Favorites,
                Views = mod.Views,
                Tags = mod.Tags,
                SteamMetadataUpdatedAt = mod.SteamMetadataUpdatedAt
            });
            return true;
        }

        private static Mod NewMod(ModList list, string id, string source, string name = "") => new()
        {
            Name = name.Length > 0 ? name : source == ModSources.SteamWorkshop ? $"Steam-{id}" : $"Mod-{id}",
            ModId = id,
            Source = source,
            Url = source == ModSources.SteamWorkshop ? $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}" : "",
            SortOrder = NextOrder(list)
        };

        private static string? ParseId(string text, string source)
        {
            if (source == ModSources.SteamWorkshop && Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Host.EndsWith("steamcommunity.com", StringComparison.OrdinalIgnoreCase))
                text = System.Web.HttpUtility.ParseQueryString(url.Query)["id"] ?? "";
            return ulong.TryParse(text, System.Globalization.NumberStyles.None, null, out var id) && id > 0 ? id.ToString() : null;
        }

        // The workshop also has blueprints, scripts and whole worlds. A server can't load those as mods.
        private static bool IsOtherContent(SteamPublishedFileDetails details)
        {
            var tags = details.Tags.Select(t => t.Tag.ToLowerInvariant()).ToList();
            return !tags.Contains("mod") && tags.Any(t => t is "blueprint" or "ingamescript" or "world" or "scenario");
        }

        private async Task<Dictionary<string, SteamPublishedFileDetails>> ApplyDetailsAsync(IEnumerable<Mod> mods)
        {
            var steamMods = mods.Where(m => m.Source == ModSources.SteamWorkshop).ToList();
            if (steamMods.Count == 0)
                return [];

            var details = await _steamService.GetPublishedFileDetailsAsync([.. steamMods.Select(m => m.ModId)]);
            foreach (var mod in steamMods)
            {
                if (details.TryGetValue(mod.ModId, out var found) && found.Result == 1)
                    ApplySteamMetadataToMod(mod, found);
            }

            return details;
        }

        private string? ExtractModName(string url)
        {
            try
            {
                // Extract from Steam Workshop URL: https://steamcommunity.com/sharedfiles/filedetails/?id=MODID
                if (url.Contains("steamcommunity.com"))
                {
                    var uri = new Uri(url);
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    var id = query["id"];
                    return string.IsNullOrEmpty(id) ? null : $"Steam-{id}";
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        public async Task<bool> RefreshSteamMetadataAsync(int modListId)
        {
            _dbContext.ChangeTracker.Clear();
            try
            {
                var mods = await _dbContext.Mods
                    .Where(m => m.ModListId == modListId && m.Source == "SteamWorkshop")
                    .ToListAsync();

                if (!mods.Any())
                    return true;

                var modIds = mods.Select(m => m.ModId).ToArray();
                var steamDetails = await _steamService.GetPublishedFileDetailsAsync(modIds);

                foreach (var mod in mods)
                {
                    // A mod that was removed from the workshop keeps the title it had.
                    if (steamDetails.TryGetValue(mod.ModId, out var details) && details.Result == 1)
                    {
                        ApplySteamMetadataToMod(mod, details);
                        // Explicitly mark as modified
                        _dbContext.Mods.Update(mod);
                    }
                }

                var changeCount = await _dbContext.SaveChangesAsync();
                System.Diagnostics.Debug.WriteLine($"RefreshSteamMetadataAsync: Updated {changeCount} mods in list {modListId}");
                return changeCount > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error refreshing metadata: {ex.Message}\n{ex.StackTrace}");
                throw;
            }
        }

        private async Task CacheSteamMetadataAsync(Mod mod)
        {
            if (mod.Source != "SteamWorkshop")
                return;

            try
            {
                var steamDetails = await _steamService.GetPublishedFileDetailsAsync(mod.ModId);

                if (steamDetails.TryGetValue(mod.ModId, out var details))
                {
                    ApplySteamMetadataToMod(mod, details);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to cache Steam metadata for mod {mod.ModId}: {ex.Message}");
                // Continue without metadata - this is not a critical failure
            }
        }

        private void ApplySteamMetadataToMod(Mod mod, SteamPublishedFileDetails details)
        {
            mod.FileSize = details.FileSize;
            mod.PreviewUrl = details.PreviewUrl;
            mod.Title = details.Title;
            mod.Description = details.Description;
            mod.TimeCreated = details.TimeCreated;
            mod.TimeUpdated = details.TimeUpdated;
            mod.Subscriptions = details.Subscriptions;
            mod.Favorites = details.Favorites;
            mod.Views = details.Views;
            mod.Tags = SerializeTags(details.Tags);
            mod.SteamMetadataUpdatedAt = DateTime.UtcNow;
        }

        private string SerializeTags(List<SteamTag> tags)
        {
            if (!tags.Any())
                return "[]";

            return System.Text.Json.JsonSerializer.Serialize(tags.Select(t => t.Tag).ToList());
        }

        private static ModListDto MapToDto(ModList modList)
        {
            return new ModListDto
            {
                Id = modList.Id,
                Name = modList.Name,
                Description = modList.Description,
                CreatedAt = modList.CreatedAt,
                UpdatedAt = modList.UpdatedAt,
                Mods = InOrder(modList).Select(MapModToDto).ToList()
            };
        }

        private static ModDto MapModToDto(Mod mod)
        {
            return new ModDto
            {
                Id = mod.Id,
                Name = mod.Name,
                ModId = mod.ModId,
                Url = mod.Url,
                Source = mod.Source,
                CreatedAt = mod.CreatedAt,
                FileSize = mod.FileSize,
                PreviewUrl = mod.PreviewUrl,
                Title = mod.Title,
                Description = mod.Description,
                TimeCreated = mod.TimeCreated,
                TimeUpdated = mod.TimeUpdated,
                Subscriptions = mod.Subscriptions,
                Favorites = mod.Favorites,
                Views = mod.Views,
                Tags = mod.Tags,
                SteamMetadataUpdatedAt = mod.SteamMetadataUpdatedAt
            };
        }
    }
}

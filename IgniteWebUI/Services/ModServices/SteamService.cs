using System.Text.Json.Serialization;
using System.Text;

namespace IgniteWebUI.Services.ModServices
{
    public interface ISteamService
    {
        Task<Dictionary<string, SteamPublishedFileDetails>> GetPublishedFileDetailsAsync(params string[] publishedFileIds);

        /// <summary>The items of each ID that is a collection. IDs of anything else are left out.</summary>
        Task<Dictionary<string, List<string>>> GetCollectionsAsync(params string[] publishedFileIds);
    }

    public class SteamService : ISteamService
    {
        private readonly HttpClient _httpClient;
        private const string SteamAPIUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";
        private const string CollectionUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetCollectionDetails/v1/";

        public SteamService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<Dictionary<string, SteamPublishedFileDetails>> GetPublishedFileDetailsAsync(params string[] publishedFileIds)
        {
            if (publishedFileIds == null || publishedFileIds.Length == 0)
                return new Dictionary<string, SteamPublishedFileDetails>();

            System.Diagnostics.Debug.WriteLine($"SteamService: Fetching {publishedFileIds.Length} mod details from Steam API");

            // Batch requests - Steam API allows up to 100 per request
            var results = new Dictionary<string, SteamPublishedFileDetails>();
            var batches = publishedFileIds.Chunk(100);

            foreach (var batch in batches)
            {
                using (var content = new FormUrlEncodedContent(BuildRequestContent(batch)))
                {
                    try
                    {
                        var response = await _httpClient.PostAsync(SteamAPIUrl, content);
                        response.EnsureSuccessStatusCode();

                        var responseContent = await response.Content.ReadAsStringAsync();
                        System.Diagnostics.Debug.WriteLine($"SteamService: Received response for batch of {batch.Length} mods");

                        var steamResponse = System.Text.Json.JsonSerializer.Deserialize<SteamApiResponse>(responseContent);

                        if (steamResponse?.Response?.PublishedFileDetails != null)
                        {
                            System.Diagnostics.Debug.WriteLine($"SteamService: Response contains {steamResponse.Response.PublishedFileDetails.Count} file details");

                            foreach (var details in steamResponse.Response.PublishedFileDetails)
                            {
                                if (!results.ContainsKey(details.PublishedFileId))
                                {
                                    results[details.PublishedFileId] = details;
                                    System.Diagnostics.Debug.WriteLine($"SteamService: Added {details.PublishedFileId} - {details.Title}");
                                }
                            }
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine($"SteamService: Response is null or empty");
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log error but don't throw - allow partial success
                        System.Diagnostics.Debug.WriteLine($"Error fetching Steam details: {ex.Message}\n{ex.StackTrace}");
                    }
                }
            }

            System.Diagnostics.Debug.WriteLine($"SteamService: Returning {results.Count} mod details total");
            return results;
        }

        public async Task<Dictionary<string, List<string>>> GetCollectionsAsync(params string[] publishedFileIds)
        {
            var collections = new Dictionary<string, List<string>>();
            foreach (var batch in publishedFileIds.Chunk(100))
            {
                using var content = new FormUrlEncodedContent(BuildRequestContent(batch, "collectioncount"));
                using var response = await _httpClient.PostAsync(CollectionUrl, content);
                response.EnsureSuccessStatusCode();
                var answer = await response.Content.ReadFromJsonAsync<SteamCollectionResponse>();
                foreach (var details in answer?.Response.Collections ?? [])
                {
                    // Type 0 is an item. The others are collections inside this one.
                    if (details is { Result: 1, Children: { } children })
                        collections[details.PublishedFileId] = [.. children.Where(c => c.FileType == 0).OrderBy(c => c.SortOrder).Select(c => c.PublishedFileId)];
                }
            }

            return collections;
        }

        private static List<KeyValuePair<string, string>> BuildRequestContent(string[] fileIds, string count = "itemcount")
        {
            var content = new List<KeyValuePair<string, string>>
            {
                new(count, fileIds.Length.ToString())
            };

            for (int i = 0; i < fileIds.Length; i++)
            {
                content.Add(new($"publishedfileids[{i}]", fileIds[i]));
            }

            return content;
        }
    }

    public class SteamApiResponse
    {
        [JsonPropertyName("response")]
        public SteamResponse Response { get; set; } = new();
    }

    public class SteamResponse
    {
        [JsonPropertyName("result")]
        public int Result { get; set; }

        [JsonPropertyName("resultcount")]
        public int ResultCount { get; set; }

        [JsonPropertyName("publishedfiledetails")]
        public List<SteamPublishedFileDetails> PublishedFileDetails { get; set; } = new();
    }

    public class SteamPublishedFileDetails
    {
        [JsonPropertyName("publishedfileid")]
        public string PublishedFileId { get; set; } = string.Empty;

        [JsonPropertyName("result")]
        public int Result { get; set; }

        [JsonPropertyName("file_size")]
        public string FileSize { get; set; } = string.Empty;

        [JsonPropertyName("preview_url")]
        public string PreviewUrl { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("time_created")]
        public long TimeCreated { get; set; }

        [JsonPropertyName("time_updated")]
        public long TimeUpdated { get; set; }

        [JsonPropertyName("subscriptions")]
        public int Subscriptions { get; set; }

        [JsonPropertyName("favorited")]
        public int Favorites { get; set; }

        [JsonPropertyName("views")]
        public int Views { get; set; }

        [JsonPropertyName("tags")]
        public List<SteamTag> Tags { get; set; } = new();
    }

    public class SteamCollectionResponse
    {
        [JsonPropertyName("response")]
        public SteamCollections Response { get; set; } = new();
    }

    public class SteamCollections
    {
        [JsonPropertyName("collectiondetails")]
        public List<SteamCollection> Collections { get; set; } = new();
    }

    public class SteamCollection
    {
        [JsonPropertyName("publishedfileid")]
        public string PublishedFileId { get; set; } = string.Empty;

        [JsonPropertyName("result")]
        public int Result { get; set; }

        [JsonPropertyName("children")]
        public List<SteamCollectionItem>? Children { get; set; }
    }

    public class SteamCollectionItem
    {
        [JsonPropertyName("publishedfileid")]
        public string PublishedFileId { get; set; } = string.Empty;

        [JsonPropertyName("sortorder")]
        public int SortOrder { get; set; }

        [JsonPropertyName("filetype")]
        public int FileType { get; set; }
    }

    public class SteamTag
    {
        [JsonPropertyName("tag")]
        public string Tag { get; set; } = string.Empty;
    }
}

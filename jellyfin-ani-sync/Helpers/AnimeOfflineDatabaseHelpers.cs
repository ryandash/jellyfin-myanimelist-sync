using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace jellyfin_ani_sync.Helpers {
    /// <summary>
    /// Resolves provider IDs from Fribb's anime-offline-database.
    /// A local copy is retained so lookups continue to work when GitHub is unavailable.
    /// </summary>
    public class AnimeOfflineDatabaseHelpers {
        private const string DatabaseUrl = "https://raw.githubusercontent.com/Fribb/anime-lists/master/anime-list-mini.json";
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);
        private static readonly SemaphoreSlim RefreshLock = new SemaphoreSlim(1, 1);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions {
            PropertyNameCaseInsensitive = true
        };

        private static Dictionary<(Source Source, int Id), AnimeEntry> _entries = new Dictionary<(Source Source, int Id), AnimeEntry>();
        private static string _loadedDirectory;
        private static bool _cacheLoaded;
        private static DateTimeOffset? _lastCheckedUtc;

        public static async Task<OfflineDatabaseResponse> GetProviderIdsFromOfflineDatabase(
            HttpClient httpClient, ILogger logger, int metadataId, Source source, string cacheDirectory) {
            await EnsureDatabaseAvailable(httpClient, logger, cacheDirectory);

            int? malId = null;
            int? aniListId = null;
            int? aniDbId = null;
            int? kitsuId = null;

            await RefreshLock.WaitAsync();
            try {
                if (_entries.TryGetValue((source, metadataId), out AnimeEntry entry)) {
                    malId = entry.MyAnimeList;
                    aniListId = entry.AniList;
                    aniDbId = entry.AniDb;
                    kitsuId = entry.Kitsu;
                }
            } finally {
                RefreshLock.Release();
            }

            // Preserve the queried ID when it is represented in the source dataset.
            switch (source) {
                case Source.Myanimelist:
                    malId ??= metadataId;
                    break;
                case Source.Anilist:
                    aniListId ??= metadataId;
                    break;
                case Source.Anidb:
                    aniDbId ??= metadataId;
                    break;
                case Source.Kitsu:
                    kitsuId ??= metadataId;
                    break;
            }

            if (malId == null && aniListId == null && aniDbId == null && kitsuId == null) {
                logger.LogDebug("No Fribb offline-database entry found for {Source} ID {Id}", source, metadataId);
                return null;
            }

            return new OfflineDatabaseResponse {
                MyAnimeList = malId,
                Anilist = aniListId,
                AniDb = aniDbId,
                Kitsu = kitsuId
            };
        }

        public static Task UpdateDatabaseIfNeeded(HttpClient httpClient, ILogger logger, string cacheDirectory) {
            return EnsureDatabaseAvailable(httpClient, logger, cacheDirectory);
        }

        private static async Task EnsureDatabaseAvailable(HttpClient httpClient, ILogger logger, string cacheDirectory) {
            await RefreshLock.WaitAsync();
            try {
                Directory.CreateDirectory(cacheDirectory);
                string databasePath = Path.Combine(cacheDirectory, "anime-list-mini.json");
                string lastCheckedPath = Path.Combine(cacheDirectory, "anime-list-mini.last-check");

                if (!_cacheLoaded || !string.Equals(_loadedDirectory, databasePath, StringComparison.OrdinalIgnoreCase)) {
                    _entries = LoadDatabase(databasePath, logger);
                    _loadedDirectory = databasePath;
                    _cacheLoaded = true;
                    _lastCheckedUtc = ReadLastChecked(lastCheckedPath);
                }

                if (_entries.Count > 0 && _lastCheckedUtc.HasValue && DateTimeOffset.UtcNow - _lastCheckedUtc.Value < RefreshInterval) {
                    return;
                }

                try {
                    using (HttpResponseMessage response = await httpClient.GetAsync(DatabaseUrl)) {
                        response.EnsureSuccessStatusCode();
                        string json = await response.Content.ReadAsStringAsync();
                        List<AnimeEntry> downloadedEntries = DeserializeDatabase(json);
                        if (downloadedEntries.Count == 0) {
                            throw new JsonException("The downloaded anime database contained no entries.");
                        }

                        // Validate and parse before replacing the existing cache.
                        string temporaryPath = databasePath + ".tmp";
                        await File.WriteAllTextAsync(temporaryPath, json);
                        File.Move(temporaryPath, databasePath, true);
                        _entries = CreateIndex(downloadedEntries);
                        _lastCheckedUtc = DateTimeOffset.UtcNow;
                        await File.WriteAllTextAsync(lastCheckedPath, _lastCheckedUtc.Value.ToString("O", CultureInfo.InvariantCulture));

                        logger.LogInformation("Updated Fribb anime offline database with {Count} entries", downloadedEntries.Count);
                    }
                } catch (Exception e) {
                    _lastCheckedUtc = DateTimeOffset.UtcNow;
                    try {
                        await File.WriteAllTextAsync(lastCheckedPath, _lastCheckedUtc.Value.ToString("O", CultureInfo.InvariantCulture));
                    } catch {
                        // The in-memory timestamp still prevents repeated attempts during this process.
                    }
                    logger.LogWarning(e, "Could not refresh Fribb anime offline database; continuing with the cached copy");
                }
            } catch (Exception e) {
                logger.LogError(e, "Could not load Fribb anime offline database");
            } finally {
                RefreshLock.Release();
            }
        }

        private static Dictionary<(Source Source, int Id), AnimeEntry> LoadDatabase(string databasePath, ILogger logger) {
            if (!File.Exists(databasePath)) {
                return new Dictionary<(Source Source, int Id), AnimeEntry>();
            }

            try {
                return CreateIndex(DeserializeDatabase(File.ReadAllText(databasePath)));
            } catch (Exception e) {
                logger.LogWarning(e, "Cached Fribb anime offline database could not be parsed");
                return new Dictionary<(Source Source, int Id), AnimeEntry>();
            }
        }

        private static List<AnimeEntry> DeserializeDatabase(string json) {
            return JsonSerializer.Deserialize<List<AnimeEntry>>(json, JsonOptions)
                ?? throw new JsonException("The anime database JSON was null.");
        }

        private static Dictionary<(Source Source, int Id), AnimeEntry> CreateIndex(IEnumerable<AnimeEntry> entries) {
            var index = new Dictionary<(Source Source, int Id), AnimeEntry>();
            foreach (AnimeEntry entry in entries) {
                foreach (Source source in Enum.GetValues(typeof(Source))) {
                    int? id = GetId(entry, source);
                    if (id.HasValue && id.Value > 0) {
                        index.TryAdd((source, id.Value), entry);
                    }
                }
            }

            return index;
        }

        private static int? GetId(AnimeEntry entry, Source source) {
            switch (source) {
                case Source.Anidb: return entry.AniDb;
                case Source.Anilist: return entry.AniList;
                case Source.Myanimelist: return entry.MyAnimeList;
                case Source.Kitsu: return entry.Kitsu;
                default: return null;
            }
        }

        private static DateTimeOffset? ReadLastChecked(string path) {
            if (!File.Exists(path)) return null;
            return DateTimeOffset.TryParse(File.ReadAllText(path), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out DateTimeOffset value) ? value : null;
        }

        public class OfflineDatabaseResponse {
            [JsonPropertyName("anilist")] public int? Anilist { get; set; }
            [JsonPropertyName("anidb")] public int? AniDb { get; set; }
            [JsonPropertyName("myanimelist")] public int? MyAnimeList { get; set; }
            [JsonPropertyName("kitsu")] public int? Kitsu { get; set; }
        }

        public class AnimeEntry {
            [JsonPropertyName("mal_id")] public int? MyAnimeList { get; set; }
            [JsonPropertyName("anidb_id")] public int? AniDb { get; set; }
            [JsonPropertyName("anilist_id")] public int? AniList { get; set; }
            [JsonPropertyName("kitsu_id")] public int? Kitsu { get; set; }
        }

        public enum Source {
            Anidb,
            Anilist,
            Myanimelist,
            Kitsu
        }

        public static Source MapFromApiName(ApiName apiName) {
            switch (apiName) {
                case ApiName.Mal:
                    return Source.Myanimelist;
                case ApiName.AniList:
                    return Source.Anilist;
                case ApiName.Kitsu:
                    return Source.Kitsu;
                default:
                    throw new ArgumentOutOfRangeException(nameof(apiName), apiName, null);
            }
        }
    }
}

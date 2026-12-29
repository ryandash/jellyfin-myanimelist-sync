using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using jellyfin_ani_sync.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace jellyfin_ani_sync_unit_tests.HelperTests;

public class AnimeOfflineDatabaseHelperTests {
    private HttpClient _httpClient;
    private readonly ILogger _logger = new NullLogger<AnimeOfflineDatabaseHelperTests>();

    private void Setup(List<Helpers.HttpCall> httpCalls) {
        Helpers.MockHttpCalls(httpCalls, ref _httpClient);
    }

    [Test]
    public async Task ResolvesProviderIdsFromFribbDatabaseWithoutMixingProviderIds() {
        const string databaseJson = "["
            + "{\"type\":\"MOVIE\",\"anidb_id\":9384,\"anilist_id\":15335,\"kitsu_id\":7241,\"mal_id\":15335},"
            + "{\"type\":\"TV\",\"anidb_id\":18693,\"anilist_id\":178083,\"kitsu_id\":48960,\"mal_id\":59088}"
            + "]";
        const string databaseUrl = "https://raw.githubusercontent.com/Fribb/anime-lists/master/anime-list-mini.json";
        Setup(new List<Helpers.HttpCall> {
            new() {
                RequestMethod = HttpMethod.Get,
                RequestUrlMatch = url => url == databaseUrl,
                ResponseCode = HttpStatusCode.OK,
                ResponseContent = databaseJson
            }
        });

        string cacheDirectory = Path.Combine(Path.GetTempPath(), "anisync-tests", Guid.NewGuid().ToString("N"));
        try {
            AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse? result =
                await AnimeOfflineDatabaseHelpers.GetProviderIdsFromOfflineDatabase(
                    _httpClient, _logger, 59088, AnimeOfflineDatabaseHelpers.Source.Myanimelist, cacheDirectory);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.MyAnimeList, Is.EqualTo(59088));
            Assert.That(result.AniDb, Is.EqualTo(18693));
            Assert.That(result.Anilist, Is.EqualTo(178083));
            Assert.That(result.Kitsu, Is.EqualTo(48960));

            AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse? anilistResult =
                await AnimeOfflineDatabaseHelpers.GetProviderIdsFromOfflineDatabase(
                    _httpClient, _logger, 178083, AnimeOfflineDatabaseHelpers.Source.Anilist, cacheDirectory);

            Assert.That(anilistResult, Is.Not.Null);
            Assert.That(anilistResult.MyAnimeList, Is.EqualTo(59088));
            Assert.That(anilistResult.AniDb, Is.EqualTo(18693));
        } finally {
            if (Directory.Exists(cacheDirectory)) {
                Directory.Delete(cacheDirectory, true);
            }
        }
    }
}

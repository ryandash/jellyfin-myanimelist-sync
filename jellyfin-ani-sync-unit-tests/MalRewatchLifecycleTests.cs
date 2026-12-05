using System;
using System.Reflection;
using System.Threading.Tasks;
using jellyfin_ani_sync;
using jellyfin_ani_sync.Api;
using jellyfin_ani_sync.Configuration;
using jellyfin_ani_sync.Helpers;
using jellyfin_ani_sync.Models;
using jellyfin_ani_sync.Models.Mal;
using Microsoft.Extensions.Logging.Abstractions;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Moq;
using NUnit.Framework;

namespace jellyfin_ani_sync_unit_tests;

public class MalRewatchLifecycleTests {
    private static (UpdateProviderStatus Provider, Mock<IApiCallHelpers> Api) CreateProvider(
        Type animeType,
        bool rewatchCompleted = true) {
        var api = new Mock<IApiCallHelpers>();
        api.Setup(x => x.UpdateAnime(
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<Status>(),
                It.IsAny<bool?>(),
                It.IsAny<int?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string>(),
                It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
                It.IsAny<bool?>()))
            .ReturnsAsync(new UpdateAnimeStatusResponse());

        var provider = new UpdateProviderStatus(
            null!,
            NullLoggerFactory.Instance,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!) {
            ApiName = ApiName.Mal,
            ApiCallHelpers = api.Object
        };

        typeof(UpdateProviderStatus)
            .GetField("_userConfig", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(provider, new UserConfig { RewatchCompleted = rewatchCompleted });
        typeof(UpdateProviderStatus)
            .GetField("_animeType", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(provider, animeType);

        return (provider, api);
    }

    private static Anime CompletedAnime(int episodeCount, int watchedEpisodes = 0, int? rewatchCount = 0,
        bool isRewatching = false, string? startDate = "2020-01-01", string? finishDate = null) => new() {
        Id = 42,
        Title = "Test anime",
        NumEpisodes = episodeCount,
        MyListStatus = new MyListStatus {
            Status = Status.Completed,
            NumEpisodesWatched = watchedEpisodes,
            RewatchCount = rewatchCount,
            IsRewatching = isRewatching,
            StartDate = startDate!,
            FinishDate = finishDate!
        }
    };

    [Test]
    public async Task CompletedSeriesStartsRewatchAtEpisodeOneAndSetsMissingStartDate() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 12, startDate: null);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 1, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            42, 1, Status.Completed, true, null,
            It.Is<DateTime?>(date => date.HasValue),
            null, null,
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            true), Times.Once);
    }

    [Test]
    public async Task CompletedSeriesDoesNotStartRewatchWhenPlaybackStartsAfterEpisodeOne() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 12);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 3, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<Status>(),
            It.IsAny<bool?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(), It.IsAny<string>(),
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            It.IsAny<bool?>()), Times.Never);
    }

    [Test]
    public async Task RewatchProgressAdvancesAndCompletionIncrementsCountInSingleUpdate() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 11, rewatchCount: 2,
            isRewatching: true, startDate: "2020-01-01");

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 12, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            42, 12, Status.Completed, false, 3,
            null, It.Is<DateTime?>(date => date.HasValue), null,
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            true), Times.Once);
    }

    [Test]
    public async Task SameOrEarlierEpisodeDoesNotChangeRewatchProgress() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 9, rewatchCount: 2,
            isRewatching: true);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 8, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<Status>(),
            It.IsAny<bool?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(), It.IsAny<string>(),
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            It.IsAny<bool?>()), Times.Never);
    }

    [Test]
    public async Task SingleEpisodeSeriesCompletesAndIncrementsCountOnFirstPlay() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(1, watchedEpisodes: 1, rewatchCount: 0, startDate: null);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 1, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            42, 1, Status.Completed, false, 1,
            It.Is<DateTime?>(date => date.HasValue),
            It.Is<DateTime?>(date => date.HasValue), null,
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            true), Times.Once);
    }

    [Test]
    public async Task MovieReplayIncrementsCountWithOneUpdate() {
        var (provider, api) = CreateProvider(typeof(Movie));
        var anime = CompletedAnime(1, watchedEpisodes: 1, rewatchCount: 4, startDate: null);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 1, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            42, 1, Status.Completed, false, 5,
            It.Is<DateTime?>(date => date.HasValue),
            It.Is<DateTime?>(date => date.HasValue), null,
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            false), Times.Once);
    }

    [Test]
    public async Task DisabledSettingSkipsNewRewatch() {
        var (provider, api) = CreateProvider(typeof(Episode), rewatchCompleted: false);
        var anime = CompletedAnime(12, watchedEpisodes: 12);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 1, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<Status>(),
            It.IsAny<bool?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(), It.IsAny<string>(),
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            It.IsAny<bool?>()), Times.Never);
    }

    [Test]
    public async Task RepeatedFinalEpisodeAfterCompletionDoesNotIncrementAgain() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 12, rewatchCount: 3,
            isRewatching: false);

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 12, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<Status>(),
            It.IsAny<bool?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(), It.IsAny<string>(),
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            It.IsAny<bool?>()), Times.Never);
    }
    [Test]
    public async Task RewatchCompletionPreservesExistingFinishDate() {
        var (provider, api) = CreateProvider(typeof(Episode));
        var anime = CompletedAnime(12, watchedEpisodes: 11, rewatchCount: 2,
            isRewatching: true, finishDate: "2021-05-10");

        Assert.That(await provider.CheckIfRewatchCompleted(anime, 12, false), Is.True);

        api.Verify(x => x.UpdateAnime(
            42, 12, Status.Completed, false, 3,
            null, null, null,
            It.IsAny<AnimeOfflineDatabaseHelpers.OfflineDatabaseResponse>(),
            true), Times.Once);
    }

}

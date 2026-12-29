using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using jellyfin_ani_sync.Helpers;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace jellyfin_ani_sync {
    /// <summary>
    /// Keeps Fribb's provider-ID database up to date independently of playback activity.
    /// </summary>
    public class TaskUpdateOfflineDatabase : IScheduledTask {
        private readonly ILogger<TaskUpdateOfflineDatabase> _logger;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IApplicationPaths _applicationPaths;

        public string Name => "AniSync Update Offline Database";
        public string Key => "UpdateOfflineDatabase";
        public string Description => "Check Fribb's anime offline database for updates.";
        public string Category => "AniSync";

        public TaskUpdateOfflineDatabase(
            ILoggerFactory loggerFactory,
            IHttpClientFactory httpClientFactory,
            IApplicationPaths applicationPaths) {
            _logger = loggerFactory.CreateLogger<TaskUpdateOfflineDatabase>();
            _httpClientFactory = httpClientFactory;
            _applicationPaths = applicationPaths;
        }

        public Task Execute(CancellationToken cancellationToken, IProgress<double> progress) {
            return ExecuteAsync(progress, cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() {
            return new[] {
                new TaskTriggerInfo {
                    Type = TaskTriggerInfoType.IntervalTrigger,
                    IntervalTicks = TimeSpan.FromDays(1).Ticks
                }
            };
        }

        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) {
            await AnimeOfflineDatabaseHelpers.UpdateDatabaseIfNeeded(
                _httpClientFactory.CreateClient(NamedClient.Default),
                _logger,
                Path.Combine(_applicationPaths.CachePath, "anisync"));
        }
    }
}

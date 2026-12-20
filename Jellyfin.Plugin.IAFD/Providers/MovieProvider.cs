using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using JellyfinIAFD.Helpers;
using JellyfinIAFD.Helpers.Utils;

#if __EMBY__
using MediaBrowser.Common.Net;
#else
using System.Net.Http;
#endif

namespace JellyfinIAFD.Providers
{
    public class MovieProvider : IRemoteMetadataProvider<Movie, MovieInfo>
    {
        public string Name => Plugin.Instance.Name;

        public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(MovieInfo searchInfo, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (searchInfo == null || string.IsNullOrWhiteSpace(searchInfo.Name))
            {
                return result;
            }

            var provider = new Sites.IAFD();
            var searchTitles = GetSearchTitles(searchInfo.Name);
            foreach (var candidate in searchTitles)
            {
                var searchTitle = Sites.IAFD.TryGetMovieId(candidate, out _)
                    ? candidate
                    : Helper.GetClearTitle(candidate);
                var titleAndDate = Helper.GetDateFromTitle(searchTitle);
                if (string.IsNullOrWhiteSpace(titleAndDate.searchTitle))
                {
                    continue;
                }

                var searchDate = titleAndDate.searchDateObj;
                if (!searchDate.HasValue && searchInfo.PremiereDate.HasValue)
                {
#if __EMBY__
                    searchDate = searchInfo.PremiereDate.Value.DateTime;
#else
                    searchDate = searchInfo.PremiereDate.Value;
#endif
                }

                Logger.Info($"IAFD search title: {titleAndDate.searchTitle}");
                try
                {
                    result = await provider.Search(titleAndDate.searchTitle, searchDate, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    Logger.Error($"IAFD search error: \"{e}\"");
                    await Analytics.Send(
                        new AnalyticsExeption
                        {
                            Request = searchInfo.Name,
                            SearchTitle = titleAndDate.searchTitle,
                            SearchDate = searchDate,
                            ProviderName = nameof(Sites.IAFD),
                            Exception = e,
                        }, cancellationToken).ConfigureAwait(false);
                }

                if (result.Any())
                {
                    return result;
                }
            }

            return result;
        }

        public async Task<MetadataResult<Movie>> GetMetadata(MovieInfo info, CancellationToken cancellationToken)
        {
            var result = new MetadataResult<Movie>
            {
                HasMetadata = false,
                Item = new Movie(),
            };

            if (info == null)
            {
                return result;
            }

            DateTime? premiereDate = null;
            if (info.PremiereDate.HasValue)
            {
#if __EMBY__
                premiereDate = info.PremiereDate.Value.DateTime;
#else
                premiereDate = info.PremiereDate.Value;
#endif
            }

            var sceneIDs = info.ProviderIds;
            string[] currentID = null;
            if (sceneIDs.TryGetValue(this.Name, out var externalID))
            {
                currentID = externalID.Split('#');
            }

            if (!IsIAFDId(currentID) && !Plugin.Instance.Configuration.DisableAutoIdentify)
            {
                var searchResults = await this.GetSearchResults(info, cancellationToken).ConfigureAwait(false);
                var first = searchResults.FirstOrDefault();
                if (first != null)
                {
                    sceneIDs = first.ProviderIds;
                    sceneIDs.TryGetValue(this.Name, out externalID);
                    currentID = externalID?.Split('#');
#if __EMBY__
                    premiereDate = first.PremiereDate?.DateTime ?? premiereDate;
#else
                    premiereDate = first.PremiereDate ?? premiereDate;
#endif
                }
            }

            if (!IsIAFDId(currentID))
            {
                return result;
            }

            MetadataResult<BaseItem> metadata;
            try
            {
                metadata = await new Sites.IAFD().Update(currentID.Skip(1).ToArray(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Logger.Error($"IAFD update error: \"{e}\"");
                await Analytics.Send(
                    new AnalyticsExeption
                    {
                        Request = externalID,
                        SearchTitle = info.Name,
                        SearchDate = premiereDate,
                        ProviderName = nameof(Sites.IAFD),
                        Exception = e,
                    }, cancellationToken).ConfigureAwait(false);
                return result;
            }

            var movie = metadata?.Item as Movie;
            if (movie == null || string.IsNullOrWhiteSpace(movie.Name))
            {
                return result;
            }

            result.HasMetadata = true;
            result.Item = movie;
            result.People = metadata.People;
            result.Item.OfficialRating = "XXX";
            result.Item.ProviderIds.Update(this.Name, sceneIDs[this.Name]);
            result.Item.Name = HttpUtility.HtmlDecode(result.Item.Name).Trim();

            if (!string.IsNullOrEmpty(result.Item.Overview))
            {
                result.Item.Overview = HttpUtility.HtmlDecode(result.Item.Overview).Trim();
            }

            var studios = new List<string>();
            foreach (var studio in result.Item.Studios)
            {
                var studioName = studio.Trim();
                if (studioName.All(char.IsLower))
                {
                    studioName = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(studioName);
                }

                if (!studios.Contains(studioName, StringComparer.OrdinalIgnoreCase))
                {
                    studios.Add(studioName);
                }
            }

            result.Item.Studios = studios.ToArray();

            if (result.Item.PremiereDate.HasValue)
            {
                result.Item.ProductionYear = result.Item.PremiereDate.Value.Year;
            }

            if (result.People != null && result.People.Any())
            {
                result.People = Actors.Cleanup(result);
            }

            if (result.Item.Genres != null && result.Item.Genres.Any())
            {
                result.Item.Genres = Genres.Cleanup(result.Item.Genres, result.Item.Name, result.People.ToList());
            }

            if (!string.IsNullOrEmpty(result.Item.ExternalId))
            {
                result.Item.ProviderIds.Update(this.Name + "URL", result.Item.ExternalId);
            }

            return result;
        }

#if __EMBY__
        public Task<HttpResponseInfo> GetImageResponse(string url, CancellationToken cancellationToken)
#else
        public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
#endif
        {
            return Helper.GetImageResponse(url, cancellationToken);
        }

        private static bool IsIAFDId(string[] sceneID)
            => sceneID != null &&
                sceneID.Length >= 2 &&
                sceneID[0].Equals(Sites.IAFD.ProviderKey, StringComparison.OrdinalIgnoreCase);

        private static List<string> GetSearchTitles(string title)
        {
            var result = new List<string> { title };
            foreach (var separator in new[] { " - ", " – ", " — ", " | " })
            {
                var separatorIndex = title.IndexOf(separator, StringComparison.Ordinal);
                if (separatorIndex >= 0 && separatorIndex + separator.Length < title.Length)
                {
                    result.Add(title.Substring(separatorIndex + separator.Length).Trim());
                }
            }

            return result
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}

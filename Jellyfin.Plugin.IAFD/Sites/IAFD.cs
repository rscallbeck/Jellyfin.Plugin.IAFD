using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using JellyfinIAFD.Helpers;
using JellyfinIAFD.Helpers.Utils;

#if __EMBY__
#else
using Jellyfin.Data.Enums;
#endif

namespace JellyfinIAFD.Sites
{
    public class IAFD : IProviderBase
    {
        public const string ProviderKey = "IAFD";

        private const string BaseUrl = "https://www.iafd.com";
        private static readonly Regex MovieIdPattern = new Regex(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}", RegexOptions.Compiled);

        public async Task<List<RemoteSearchResult>> Search(string searchTitle, DateTime? searchDate, CancellationToken cancellationToken)
        {
            var result = new List<RemoteSearchResult>();
            if (string.IsNullOrWhiteSpace(searchTitle))
            {
                return result;
            }

            if (TryGetMovieId(searchTitle, out var movieId))
            {
                var sceneUrl = $"{BaseUrl}/title.rme/id={movieId:D}";
                var sceneData = await HTML.ElementFromURL(sceneUrl, cancellationToken).ConfigureAwait(false);
                var title = sceneData.SelectSingleText("//h1");
                if (string.IsNullOrWhiteSpace(title))
                {
                    return result;
                }

                var sceneName = Regex.Replace(WebUtility.HtmlDecode(title).Trim(), @"\s*\(\d{4}\)$", string.Empty).Trim();
                var imageUrl = sceneData.SelectSingleText("//a[contains(@rel, 'covers')]/@href");
                if (!string.IsNullOrWhiteSpace(imageUrl) && Uri.TryCreate(new Uri(BaseUrl), imageUrl, out var imageUri))
                {
                    imageUrl = imageUri.AbsoluteUri;
                }
                else
                {
                    imageUrl = null;
                }

                var directResult = new RemoteSearchResult
                {
                    Name = sceneName,
                    ImageUrl = imageUrl,
                    ProviderIds = { { Plugin.Instance.Name, $"{ProviderKey}#{Helper.Encode(sceneUrl)}" } },
                };

                var yearMatch = Regex.Match(title, @"\((?<year>\d{4})\)$");
                if (yearMatch.Success && int.TryParse(yearMatch.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var productionYear))
                {
                    directResult.ProductionYear = productionYear;
                }

                if (searchDate.HasValue && (!directResult.ProductionYear.HasValue || directResult.ProductionYear == searchDate.Value.Year))
                {
                    directResult.PremiereDate = searchDate.Value;
                }

                result.Add(directResult);
                return result;
            }

            var url = $"{BaseUrl}/results.asp?searchtype=comprehensive&searchstring={Uri.EscapeDataString(searchTitle)}";
            var data = await HTML.ElementFromURL(url, cancellationToken).ConfigureAwait(false);
            var results = data.SelectNodesSafe("//table[@id='titleresult']//a[contains(@href, 'title.rme')]");
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var node in results)
            {
                var href = WebUtility.HtmlDecode(node.SelectSingleText("./@href"));
                if (!Uri.TryCreate(new Uri(BaseUrl), href, out var sceneUri) || !IsIAFDHost(sceneUri.Host))
                {
                    continue;
                }

                var sceneUrl = sceneUri.AbsoluteUri;
                if (!seenUrls.Add(sceneUrl))
                {
                    continue;
                }

                var sceneName = WebUtility.HtmlDecode(node.InnerText).Trim();
                if (string.IsNullOrWhiteSpace(sceneName))
                {
                    sceneName = WebUtility.HtmlDecode(node.SelectSingleText(".//img/@alt")).Trim();
                }

                if (string.IsNullOrWhiteSpace(sceneName))
                {
                    continue;
                }

                var imageUrl = node.SelectSingleText(".//img/@src");
                if (!string.IsNullOrEmpty(imageUrl) && Uri.TryCreate(new Uri(BaseUrl), imageUrl, out var imageUri))
                {
                    imageUrl = imageUri.AbsoluteUri;
                }
                else
                {
                    imageUrl = null;
                }

                var resultItem = new RemoteSearchResult
                {
                    Name = sceneName,
                    ImageUrl = imageUrl,
                    ProviderIds = { { Plugin.Instance.Name, $"{ProviderKey}#{Helper.Encode(sceneUrl)}" } },
                };

                var yearMatch = Regex.Match(sceneUri.AbsoluteUri + " " + sceneName, @"(?:year=|\()(?<year>\d{4})");
                if (yearMatch.Success && int.TryParse(yearMatch.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var productionYear))
                {
                    resultItem.ProductionYear = productionYear;
                }

                if (searchDate.HasValue && (!resultItem.ProductionYear.HasValue || resultItem.ProductionYear == searchDate.Value.Year))
                {
                    resultItem.PremiereDate = searchDate.Value;
                }

                result.Add(resultItem);
            }

            return result
                .OrderByDescending(item => item.ProductionYear.HasValue && searchDate.HasValue && item.ProductionYear.Value == searchDate.Value.Year)
                .ThenByDescending(item => 100 - LevenshteinDistance.Calculate(searchTitle, Helper.GetClearTitle(item.Name), StringComparison.OrdinalIgnoreCase))
                .Take(20)
                .ToList();
        }

        internal static bool TryGetMovieId(string searchTitle, out Guid movieId)
        {
            movieId = default;
            if (string.IsNullOrWhiteSpace(searchTitle))
            {
                return false;
            }

            var idMatch = MovieIdPattern.Match(searchTitle);
            if (!idMatch.Success || !Guid.TryParse(idMatch.Value, out movieId))
            {
                return false;
            }

            if (searchTitle.Contains("://", StringComparison.Ordinal) ||
                searchTitle.Contains("iafd.com", StringComparison.OrdinalIgnoreCase))
            {
                return Regex.IsMatch(
                    searchTitle,
                    @"(?:https?://)?(?:[a-z0-9-]+\.)*iafd\.com/title\.rme(?:/|\?|$)",
                    RegexOptions.IgnoreCase);
            }

            return true;
        }

        public async Task<MetadataResult<BaseItem>> Update(string[] sceneID, CancellationToken cancellationToken)
        {
            var result = new MetadataResult<BaseItem>
            {
                Item = new Movie(),
                People = new List<PersonInfo>(),
            };

            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneUrl = Helper.Decode(sceneID[0]);
            if (!Uri.TryCreate(sceneUrl, UriKind.Absolute, out var sceneUri) || !IsIAFDHost(sceneUri.Host))
            {
                return null;
            }

            var sceneData = await HTML.ElementFromURL(sceneUri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
            var title = sceneData.SelectSingleText("//h1");
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            result.Item.Name = Regex.Replace(WebUtility.HtmlDecode(title).Trim(), @"\s*\(\d{4}\)$", string.Empty).Trim();
            result.Item.ExternalId = sceneUri.AbsoluteUri;

            var synopsis = sceneData.SelectSingleText("//div[@id='synopsis']//div[contains(@class, 'padded-panel')]");
            if (string.IsNullOrWhiteSpace(synopsis))
            {
                synopsis = sceneData.SelectSingleText("//div[@id='sceneinfo']//ul");
            }

            result.Item.Overview = WebUtility.HtmlDecode(synopsis).Trim();

            var studio = GetField(sceneData, "Studio");
            if (string.IsNullOrWhiteSpace(studio))
            {
                studio = GetField(sceneData, "Distributor");
            }

            if (!string.IsNullOrWhiteSpace(studio))
            {
                result.Item.AddStudio(WebUtility.HtmlDecode(studio).Trim());
            }

            var releaseDate = GetField(sceneData, "Release Date");
            if (DateTime.TryParseExact(
                releaseDate,
                new[] { "MMMM d, yyyy", "MMMM dd, yyyy", "MMM d, yyyy", "MMM dd, yyyy", "M/d/yyyy", "yyyy-MM-dd" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var premiereDate))
            {
                result.Item.PremiereDate = premiereDate;
                result.Item.ProductionYear = premiereDate.Year;
            }
            else
            {
                var yearMatch = Regex.Match(releaseDate + " " + sceneUri.Query + sceneUri.AbsolutePath, @"(?:year=|\b)(?<year>\d{4})(?:\b|$)");
                if (yearMatch.Success && int.TryParse(yearMatch.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var productionYear))
                {
                    result.Item.ProductionYear = productionYear;
                }
            }

            var cast = sceneData.SelectNodesSafe("//div[contains(concat(' ', normalize-space(@class), ' '), ' castbox ') and not(contains(concat(' ', normalize-space(@class), ' '), ' nonsex '))]//a[img]");
            foreach (var actorNode in cast)
            {
                var actorName = WebUtility.HtmlDecode(actorNode.InnerText).Trim();
                if (string.IsNullOrWhiteSpace(actorName))
                {
                    actorName = WebUtility.HtmlDecode(actorNode.SelectSingleText(".//img/@alt")).Trim();
                }

                if (string.IsNullOrWhiteSpace(actorName))
                {
                    continue;
                }

                var imageUrl = actorNode.SelectSingleText(".//img/@src");
                if (!string.IsNullOrEmpty(imageUrl) && Uri.TryCreate(new Uri(BaseUrl), imageUrl, out var imageUri))
                {
                    imageUrl = imageUri.AbsoluteUri;
                }
                else
                {
                    imageUrl = null;
                }

                var person = new PersonInfo
                {
                    Name = actorName,
                    ImageUrl = imageUrl,
                };
#if __EMBY__
                person.Type = PersonType.Actor;
#else
                person.Type = PersonKind.Actor;
#endif
#if __EMBY__
                result.People.Add(person);
#else
                result.AddPerson(person);
#endif
            }

            var directors = sceneData.SelectNodesSafe("//p[contains(@class, 'bioheading') and contains(., 'Director')]/following-sibling::p[contains(@class, 'biodata')][1]//a");
            foreach (var directorNode in directors)
            {
                var directorName = WebUtility.HtmlDecode(directorNode.InnerText).Trim();
                if (string.IsNullOrWhiteSpace(directorName))
                {
                    continue;
                }

                var director = new PersonInfo
                {
                    Name = directorName,
                };
#if __EMBY__
                director.Type = PersonType.Director;
#else
                director.Type = PersonKind.Director;
#endif
#if __EMBY__
                result.People.Add(director);
#else
                result.AddPerson(director);
#endif
            }

            return result;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(string[] sceneID, BaseItem item, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (sceneID == null || sceneID.Length == 0)
            {
                return result;
            }

            var sceneUrl = Helper.Decode(sceneID[0]);
            if (!Uri.TryCreate(sceneUrl, UriKind.Absolute, out var sceneUri) || !IsIAFDHost(sceneUri.Host))
            {
                return result;
            }

            var sceneData = await HTML.ElementFromURL(sceneUri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
            var imageNodes = sceneData.SelectNodesSafe("//a[contains(@rel, 'covers')]");
            foreach (var imageNode in imageNodes)
            {
                var imageUrl = WebUtility.HtmlDecode(imageNode.Attributes["href"]?.Value ?? string.Empty).Trim();
                if (Uri.TryCreate(new Uri(BaseUrl), imageUrl, out var imageUri))
                {
                    result.Add(new RemoteImageInfo
                    {
                        Url = imageUri.AbsoluteUri,
                        Type = ImageType.Primary,
                    });
                }
            }

            return result;
        }

        private static string GetField(HtmlAgilityPack.HtmlNode source, string label)
        {
            var heading = source.SelectSingleNode($"//p[contains(@class, 'bioheading') and contains(translate(normalize-space(.), 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz'), '{label.ToLowerInvariant()}')]");
            return WebUtility.HtmlDecode(heading?.SelectSingleNode("following-sibling::p[contains(@class, 'biodata')][1]")?.InnerText ?? string.Empty).Trim();
        }

        private static bool IsIAFDHost(string host)
            => host.Equals("iafd.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".iafd.com", StringComparison.OrdinalIgnoreCase);
    }
}

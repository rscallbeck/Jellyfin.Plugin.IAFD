using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using JellyfinIAFD.Configuration;
using JellyfinIAFD.Helpers;
using JellyfinIAFD.Helpers.Utils;

#if __EMBY__
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Configuration;
#else
using System.Net.Http;
#endif

namespace JellyfinIAFD.Providers
{
    public class ActorImageProvider : IRemoteImageProvider
    {
        public string Name => Plugin.Instance.Name;

        public static async Task<List<RemoteImageInfo>> GetActorPhotos(string name, CancellationToken cancellationToken)
        {
            var result = new List<RemoteImageInfo>();
            if (string.IsNullOrWhiteSpace(name))
            {
                return result;
            }

            var names = new List<string> { name };
            if (Plugin.Instance.Configuration.JAVActorNamingStyle == JAVActorNamingStyle.JapaneseStyle)
            {
                var reversedName = string.Join(" ", name.Split().Reverse());
                if (!reversedName.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(reversedName);
                }
            }

            foreach (var actorName in names)
            {
                try
                {
                    var imageUrl = await GetFromIAFD(actorName, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(imageUrl) && !result.Any(image => image.Url.Equals(imageUrl, StringComparison.OrdinalIgnoreCase)))
                    {
                        result.Add(new RemoteImageInfo
                        {
                            ProviderName = Plugin.Instance.Name,
                            Url = imageUrl,
                            Type = ImageType.Primary,
                        });
                    }
                }
                catch (Exception e)
                {
                    Logger.Error($"GetActorPhotos error: \"{e}\"");
                    await Analytics.Send(
                        new AnalyticsExeption
                        {
                            Request = actorName,
                            ProviderName = nameof(Sites.IAFD),
                            Exception = e,
                        }, cancellationToken).ConfigureAwait(false);
                }
            }

            return result;
        }

        public bool Supports(BaseItem item) => item is Person;

        public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
            => new List<ImageType> { ImageType.Primary };

#if __EMBY__
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, LibraryOptions libraryOptions, CancellationToken cancellationToken)
#else
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
#endif
        {
            if (item == null)
            {
                return new List<RemoteImageInfo>();
            }

            var images = await GetActorPhotos(item.Name, cancellationToken).ConfigureAwait(false);
            images = await ImageHelper.GetImagesSizeAndValidate(images, cancellationToken).ConfigureAwait(false);
            return images.OrderByDescending(image => image.Height).ToList();
        }

#if __EMBY__
        public Task<HttpResponseInfo> GetImageResponse(string url, CancellationToken cancellationToken)
#else
        public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
#endif
        {
            return Helper.GetImageResponse(url, cancellationToken);
        }

        private static async Task<string> GetFromIAFD(string name, CancellationToken cancellationToken)
        {
            var searchUrl = $"https://www.iafd.com/results.asp?searchtype=comprehensive&searchstring={Uri.EscapeDataString(name)}";
            var searchData = await HTML.ElementFromURL(searchUrl, cancellationToken).ConfigureAwait(false);
            var actorPageUrl = searchData.SelectSingleText("(//table[@id='tblFem' or @id='tblMal']//tbody//a[contains(@href, 'person.rme')]/@href)[1]");
            if (string.IsNullOrWhiteSpace(actorPageUrl) || !Uri.TryCreate(new Uri("https://www.iafd.com"), actorPageUrl, out var actorUri))
            {
                return null;
            }

            var actorPage = await HTML.ElementFromURL(actorUri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
            var actorImage = actorPage.SelectSingleText("//div[@id='headshot']//img/@src");
            if (string.IsNullOrWhiteSpace(actorImage) || actorImage.Contains("nophoto", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Uri.TryCreate(new Uri("https://www.iafd.com"), actorImage, out var imageUri)
                ? imageUri.AbsoluteUri
                : null;
        }
    }
}

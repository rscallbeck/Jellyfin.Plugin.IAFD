using System;
using System.Collections.Generic;
using System.Linq;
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
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Configuration;
#else
using System.Net.Http;
#endif

namespace JellyfinIAFD.Providers
{
    public class MovieImageProvider : IRemoteImageProvider
    {
        public string Name => Plugin.Instance.Name;

        public bool Supports(BaseItem item) => item is Movie;

        public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
            => new List<ImageType>
            {
                ImageType.Primary,
                ImageType.Backdrop,
            };

#if __EMBY__
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, LibraryOptions libraryOptions, CancellationToken cancellationToken)
#else
        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
#endif
        {
            if (item == null || !item.ProviderIds.TryGetValue(this.Name, out var externalID))
            {
                return new List<RemoteImageInfo>();
            }

            var currentID = externalID.Split('#');
            if (currentID.Length < 2 || !currentID[0].Equals(Sites.IAFD.ProviderKey, StringComparison.OrdinalIgnoreCase))
            {
                return new List<RemoteImageInfo>();
            }

            IEnumerable<RemoteImageInfo> images;
            try
            {
                images = await new Sites.IAFD().GetImages(currentID.Skip(1).ToArray(), item, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Logger.Error($"GetImages error: \"{e}\"");
                await Analytics.Send(
                    new AnalyticsExeption
                    {
                        Request = string.Join("#", currentID.Skip(1)),
                        ProviderName = nameof(Sites.IAFD),
                        Exception = e,
                    }, cancellationToken).ConfigureAwait(false);
                return new List<RemoteImageInfo>();
            }

            return await ImageHelper.GetImagesSizeAndValidate(images, cancellationToken).ConfigureAwait(false);
        }

#if __EMBY__
        public Task<HttpResponseInfo> GetImageResponse(string url, CancellationToken cancellationToken)
#else
        public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
#endif
        {
            return Helper.GetImageResponse(url, cancellationToken);
        }
    }
}

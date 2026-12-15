using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;

namespace JellyfinIAFD.Sites
{
    internal interface IProviderBase
    {
        Task<List<RemoteSearchResult>> Search(string searchTitle, DateTime? searchDate, CancellationToken cancellationToken);

        Task<MetadataResult<BaseItem>> Update(string[] sceneID, CancellationToken cancellationToken);

        Task<IEnumerable<RemoteImageInfo>> GetImages(string[] sceneID, BaseItem item, CancellationToken cancellationToken);
    }
}

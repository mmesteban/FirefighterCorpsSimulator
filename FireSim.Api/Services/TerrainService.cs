using FireSim.Api.Contracts;
using FireSim.Terrain;
using FireSim.Terrain.Geo;
using Microsoft.Extensions.Options;

namespace FireSim.Api.Services
{
    public sealed record StoredGrid(TerrainGrid Grid, TerrainSource Source);

    /// <summary>
    /// Builds terrain grids. A fresh builder (and so fresh in-memory tile caches) is used per request,
    /// so a long-running server does not accumulate raster tiles in memory; repeat requests for the
    /// same area are served from the on-disk tile cache instead.
    /// </summary>
    public sealed class TerrainService
    {
        public const string HttpClientName = "terrain";

        private readonly IHttpClientFactory _httpFactory;
        private readonly string _cacheDirectory;

        public TerrainService(IHttpClientFactory httpFactory, IOptions<ApiOptions> options)
        {
            _httpFactory = httpFactory;
            _cacheDirectory = options.Value.ResolveTerrainCacheDirectory();
        }

        public Task<TerrainGrid> BuildAsync(GridRequest request, TerrainSource source, CancellationToken ct)
        {
            var builder = source switch
            {
                TerrainSource.Synthetic => TerrainGridBuilder.CreateSynthetic(),
                _ => TerrainGridBuilder.CreateDefault(_httpFactory.CreateClient(HttpClientName), _cacheDirectory),
            };
            return builder.BuildAsync(request, ct);
        }

        public static string[] AttributionFor(TerrainSource source) => source switch
        {
            TerrainSource.Copernicus =>
            [
                "Contains modified Copernicus DEM data (© DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018, provided under COPERNICUS by the European Union and ESA)",
                "© ESA WorldCover project 2021 / Contains modified Copernicus Sentinel data (2021) processed by ESA WorldCover consortium (CC-BY 4.0)",
            ],
            _ => ["Synthetic terrain (not real data)"],
        };
    }
}

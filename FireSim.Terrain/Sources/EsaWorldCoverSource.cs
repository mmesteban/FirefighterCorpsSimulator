using FireSim.Terrain.Geo;
using FireSim.Terrain.GeoTiff;
using FireSim.Terrain.LandCover;

namespace FireSim.Terrain.Sources
{
    /// <summary>
    /// Land cover from ESA WorldCover 2021 v200 (10 m, global), read from the public AWS Open Data
    /// bucket as 3°×3° Cloud-Optimized GeoTIFFs. No account or API key needed.
    /// Licence: CC-BY 4.0, "© ESA WorldCover project 2021 / Contains modified Copernicus Sentinel data
    /// (2021) processed by ESA WorldCover consortium". Attribution is required.
    /// Tiles that do not exist (open ocean) give <see cref="LandCoverClass.PermanentWater"/>.
    /// </summary>
    public sealed class EsaWorldCoverSource : TiledCogSource, ILandCoverSource
    {
        private const string BaseUrl = "https://esa-worldcover.s3.eu-central-1.amazonaws.com/v200/2021/map/";

        public EsaWorldCoverSource(HttpClient http, string? cacheDirectory = null) : base(http, cacheDirectory) { }

        protected override int TileSizeDegrees => 3;

        /// <summary>1/12000° (≈10 m) pixels.</summary>
        public double LandCoverResolutionMeters => 10;

        protected override Uri GetTileUri(int lat, int lon) =>
            new($"{BaseUrl}ESA_WorldCover_10m_2021_v200_{FormatLat(lat)}{FormatLon(lon)}_Map.tif");

        public async Task<LandCoverClass[]> GetLandCoverAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
        {
            float[] raw = await SampleAsync(points, RasterSampling.Nearest, ct).ConfigureAwait(false);
            var classes = new LandCoverClass[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                classes[i] = float.IsNaN(raw[i])
                    ? LandCoverClass.PermanentWater
                    : LandCoverClassExtensions.FromRaw((int)raw[i]);
            return classes;
        }
    }
}

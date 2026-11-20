using FireSim.Terrain.Geo;
using FireSim.Terrain.GeoTiff;

namespace FireSim.Terrain.Sources
{
    /// <summary>
    /// Elevation from the Copernicus DEM GLO-30 (≈30 m, global), read from the public AWS Open Data
    /// bucket as 1°×1° Cloud-Optimized GeoTIFFs. No account or API key needed.
    /// Licence: Copernicus DEM, © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018,
    /// provided under COPERNICUS by the European Union and ESA. Attribution is required.
    /// Tiles that do not exist (open ocean) give height 0.
    /// </summary>
    public sealed class CopernicusDemSource : TiledCogSource, IElevationSource
    {
        private const string BaseUrl = "https://copernicus-dem-30m.s3.amazonaws.com/";

        public CopernicusDemSource(HttpClient http, string? cacheDirectory = null) : base(http, cacheDirectory) { }

        protected override int TileSizeDegrees => 1;

        /// <summary>1 arc-second (≈30 m) pixels.</summary>
        public double ElevationResolutionMeters => 30;

        protected override Uri GetTileUri(int lat, int lon)
        {
            string name = $"Copernicus_DSM_COG_10_{FormatLat(lat)}_00_{FormatLon(lon)}_00_DEM";
            return new Uri($"{BaseUrl}{name}/{name}.tif");
        }

        public async Task<float[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
        {
            float[] heights = await SampleAsync(points, RasterSampling.Bilinear, ct).ConfigureAwait(false);
            for (int i = 0; i < heights.Length; i++)
                if (float.IsNaN(heights[i])) heights[i] = 0f;
            return heights;
        }
    }
}

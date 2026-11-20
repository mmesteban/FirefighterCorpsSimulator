using System.Collections.Concurrent;
using FireSim.Terrain.Geo;
using FireSim.Terrain.GeoTiff;

namespace FireSim.Terrain.Sources
{
    /// <summary>
    /// Base for global rasters published as one Cloud-Optimized GeoTIFF per lat/lon square
    /// (e.g. 1°×1° DEM tiles, 3°×3° land-cover tiles). Groups points by file, opens each file once
    /// and samples it. Points that fall in a file that does not exist get NaN.
    /// </summary>
    public abstract class TiledCogSource
    {
        private readonly HttpRangeReader _reader;
        private readonly ConcurrentDictionary<(int Lat, int Lon), Lazy<Task<CloudGeoTiff?>>> _files = new();

        protected TiledCogSource(HttpClient http, string? cacheDirectory)
        {
            _reader = new HttpRangeReader(http, cacheDirectory);
        }

        /// <summary>Size of one file's square in degrees.</summary>
        protected abstract int TileSizeDegrees { get; }

        /// <summary>URL of the file whose south-west corner is (<paramref name="lat"/>, <paramref name="lon"/>).</summary>
        protected abstract Uri GetTileUri(int lat, int lon);

        protected async Task<float[]> SampleAsync(IReadOnlyList<GeoPoint> points, RasterSampling sampling, CancellationToken ct)
        {
            var result = new float[points.Count];
            var groups = Enumerable.Range(0, points.Count).GroupBy(i => TileKey(points[i]));

            await Task.WhenAll(groups.Select(async group =>
            {
                int[] indices = group.ToArray();
                CloudGeoTiff? file = await OpenAsync(group.Key, ct).ConfigureAwait(false);
                if (file is null)
                {
                    foreach (int i in indices) result[i] = float.NaN;
                    return;
                }

                float[] values = await file.SampleAsync(indices.Select(i => points[i]).ToArray(), sampling, ct).ConfigureAwait(false);
                for (int k = 0; k < indices.Length; k++)
                    result[indices[k]] = values[k];
            })).ConfigureAwait(false);

            return result;
        }

        private (int Lat, int Lon) TileKey(GeoPoint p)
        {
            int size = TileSizeDegrees;
            int lat = (int)Math.Floor(p.Latitude / size) * size;
            int lon = (int)Math.Floor(p.Longitude / size) * size;
            if (lon >= 180) lon -= 360; // longitude exactly +180 belongs to the -180 file
            return (lat, lon);
        }

        private Task<CloudGeoTiff?> OpenAsync((int Lat, int Lon) key, CancellationToken ct)
        {
            var lazy = _files.GetOrAdd(key, k => new Lazy<Task<CloudGeoTiff?>>(
                () => CloudGeoTiff.OpenAsync(_reader, GetTileUri(k.Lat, k.Lon), ct)));
            var task = lazy.Value;
            // Do not keep a failed open (network error, cancellation) around: allow a retry.
            task.ContinueWith(t => _files.TryRemove(new KeyValuePair<(int, int), Lazy<Task<CloudGeoTiff?>>>(key, lazy)),
                CancellationToken.None, TaskContinuationOptions.NotOnRanToCompletion, TaskScheduler.Default);
            return task;
        }

        /// <summary>Formats a tile corner like "N40" / "S01" or "W004" / "E000".</summary>
        protected static string FormatLat(int lat) => (lat < 0 ? "S" : "N") + Math.Abs(lat).ToString("00");
        protected static string FormatLon(int lon) => (lon < 0 ? "W" : "E") + Math.Abs(lon).ToString("000");
    }
}

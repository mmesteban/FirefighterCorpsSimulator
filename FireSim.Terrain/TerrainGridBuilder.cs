using FireSim.Terrain.Geo;
using FireSim.Terrain.LandCover;
using FireSim.Terrain.Sources;

namespace FireSim.Terrain
{
    /// <summary>
    /// Builds a <see cref="TerrainGrid"/> for a user-selected area from an elevation and a land-cover source.
    /// <para>
    /// Height is sampled (bilinearly, by the source) at each cell centre. Land cover is sampled on an
    /// n×n sub-grid inside each cell and the most frequent class wins, so a 30 m cell over a 10 m raster
    /// reflects what mostly covers it, not one pixel. n adapts to the cell size: about one sample per
    /// source pixel across the cell (see <see cref="GetAdaptiveSamplesPerAxis"/>), so cells at or below
    /// the source resolution (e.g. 5 m or 1 m) cost a single sample each.
    /// </para>
    /// </summary>
    public sealed class TerrainGridBuilder
    {
        /// <summary>Upper bound for adaptive sampling (25 samples per cell); larger cells are still voted fairly.</summary>
        public const int MaxAdaptiveSamplesPerAxis = 5;

        private readonly IElevationSource _elevation;
        private readonly ILandCoverSource _landCover;
        private readonly LandCoverFuelMapper _fuelMapper;

        /// <summary>
        /// Fixed land-cover samples per cell side (1 = cell centre only), or null (default) to adapt
        /// to the cell size and the land-cover source resolution.
        /// </summary>
        public int? LandCoverSamplesPerAxis { get; init; }

        public TerrainGridBuilder(IElevationSource elevation, ILandCoverSource landCover, LandCoverFuelMapper? fuelMapper = null)
        {
            _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
            _landCover = landCover ?? throw new ArgumentNullException(nameof(landCover));
            _fuelMapper = fuelMapper ?? new LandCoverFuelMapper();
        }

        /// <summary>Uses public Copernicus DEM GLO-30 heights and ESA WorldCover land cover (internet access needed).</summary>
        public static TerrainGridBuilder CreateDefault(HttpClient http, string? cacheDirectory = null) =>
            new(new CopernicusDemSource(http, cacheDirectory), new EsaWorldCoverSource(http, cacheDirectory));

        /// <summary>Uses offline, deterministic synthetic terrain.</summary>
        public static TerrainGridBuilder CreateSynthetic()
        {
            var synthetic = new SyntheticTerrainSource();
            return new TerrainGridBuilder(synthetic, synthetic);
        }

        public async Task<TerrainGrid> BuildAsync(GridRequest request, CancellationToken ct = default)
        {
            if (LandCoverSamplesPerAxis < 1)
                throw new InvalidOperationException($"{nameof(LandCoverSamplesPerAxis)} must be at least 1.");

            var geometry = new GridGeometry(request);
            int w = geometry.Width, h = geometry.Height;
            int samplesPerAxis = LandCoverSamplesPerAxis
                ?? GetAdaptiveSamplesPerAxis(request.CellSizeMeters, _landCover.LandCoverResolutionMeters);

            GeoPoint[] centers = geometry.GetCellCenters();
            GeoPoint[] landCoverPoints = GetLandCoverSamplePoints(geometry, samplesPerAxis);

            Task<float[]> heightsTask = _elevation.GetElevationsAsync(centers, ct);
            Task<LandCoverClass[]> landCoverTask = _landCover.GetLandCoverAsync(landCoverPoints, ct);
            await Task.WhenAll(heightsTask, landCoverTask).ConfigureAwait(false);

            float[] flatHeights = heightsTask.Result;
            LandCoverClass[] samples = landCoverTask.Result;
            if (flatHeights.Length != centers.Length)
                throw new InvalidOperationException("Elevation source returned the wrong number of values.");
            if (samples.Length != landCoverPoints.Length)
                throw new InvalidOperationException("Land-cover source returned the wrong number of values.");

            var heights = new float[w, h];
            var landCover = new LandCoverClass[w, h];
            var fuelIds = new string[w, h];
            int perCell = samplesPerAxis * samplesPerAxis;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int cell = y * w + x;
                    float height = flatHeights[cell];
                    if (!float.IsFinite(height))
                        throw new InvalidOperationException($"Elevation source returned {height} at cell ({x},{y}).");

                    heights[x, y] = height;
                    landCover[x, y] = MostFrequent(samples.AsSpan(cell * perCell, perCell), samplesPerAxis);
                    fuelIds[x, y] = _fuelMapper.GetFuelId(landCover[x, y]);
                }
            }

            var resolution = new TerrainResolution(
                request.CellSizeMeters,
                _elevation.ElevationResolutionMeters,
                _landCover.LandCoverResolutionMeters,
                samplesPerAxis);
            return new TerrainGrid(geometry, heights, landCover, fuelIds, resolution);
        }

        /// <summary>
        /// About one sample per source pixel across a cell: ceil(cell / pixel), clamped to
        /// [1, <see cref="MaxAdaptiveSamplesPerAxis"/>]. E.g. over 10 m land cover: 1 m, 5 m or 10 m cells → 1,
        /// 30 m → 3, 50 m and up → 5.
        /// </summary>
        public static int GetAdaptiveSamplesPerAxis(double cellSizeMeters, double sourceResolutionMeters)
        {
            if (!(sourceResolutionMeters > 0) || !double.IsFinite(sourceResolutionMeters))
                return 1;
            // Small tolerance so an exact multiple (30 / 10) is not pushed up by floating-point noise.
            double ratio = cellSizeMeters / sourceResolutionMeters - 1e-9;
            return (int)Math.Clamp(Math.Ceiling(ratio), 1, MaxAdaptiveSamplesPerAxis);
        }

        /// <summary>Sub-cell sample points, grouped per cell in row-major cell order.</summary>
        private static GeoPoint[] GetLandCoverSamplePoints(GridGeometry geometry, int n)
        {
            var points = new GeoPoint[geometry.Width * geometry.Height * n * n];
            int k = 0;
            for (int y = 0; y < geometry.Height; y++)
                for (int x = 0; x < geometry.Width; x++)
                    for (int sy = 0; sy < n; sy++)
                        for (int sx = 0; sx < n; sx++)
                            points[k++] = geometry.GetPoint(x + (sx + 0.5) / n, y + (sy + 0.5) / n);
            return points;
        }

        /// <summary>Majority vote; ties go to the class at the cell centre if it is among them, else the first seen.</summary>
        internal static LandCoverClass MostFrequent(ReadOnlySpan<LandCoverClass> samples, int samplesPerAxis)
        {
            Span<int> counts = stackalloc int[256];
            int best = 0;
            foreach (var s in samples)
                best = Math.Max(best, ++counts[(byte)s]);

            if (samplesPerAxis % 2 == 1)
            {
                var center = samples[(samplesPerAxis / 2) * samplesPerAxis + samplesPerAxis / 2];
                if (counts[(byte)center] == best) return center;
            }
            foreach (var s in samples)
                if (counts[(byte)s] == best) return s;
            return LandCoverClass.Unknown;
        }
    }
}

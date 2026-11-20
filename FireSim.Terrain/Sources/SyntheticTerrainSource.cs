using FireSim.Terrain.Geo;
using FireSim.Terrain.LandCover;

namespace FireSim.Terrain.Sources
{
    /// <summary>
    /// Offline, deterministic terrain: rolling hills and a vegetation mosaic computed from the
    /// coordinates alone. For tests, demos and developing the API/frontend without network access.
    /// The same position always gives the same height and land cover.
    /// </summary>
    public sealed class SyntheticTerrainSource : IElevationSource, ILandCoverSource
    {
        private const double MetersPerDegree = 111_320.0;

        public float BaseHeightMeters { get; init; } = 300f;
        public float ReliefMeters { get; init; } = 120f;

        /// <summary>The fields are continuous; these mimic the real sources so the builder behaves the same.</summary>
        public double ElevationResolutionMeters { get; init; } = 30;
        public double LandCoverResolutionMeters { get; init; } = 10;

        public Task<float[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
        {
            var heights = new float[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var (x, y) = ToMeters(points[i]);
                double hills = 0.5 * Math.Sin(x / 900.0) * Math.Cos(y / 1100.0)
                             + 0.3 * Math.Sin((x + y) / 450.0)
                             + 0.2 * Math.Cos((x - 2 * y) / 260.0);
                heights[i] = (float)(BaseHeightMeters + ReliefMeters * hills);
            }
            return Task.FromResult(heights);
        }

        public Task<LandCoverClass[]> GetLandCoverAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
        {
            var classes = new LandCoverClass[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var (x, y) = ToMeters(points[i]);
                // A meandering river band, then vegetation zones from a second field.
                double river = Math.Abs(y % 4000.0 - 2000.0 - 300.0 * Math.Sin(x / 700.0));
                double v = Math.Sin(x / 600.0) + Math.Cos(y / 750.0) + 0.5 * Math.Sin((x + 3 * y) / 300.0);

                classes[i] = river < 40 ? LandCoverClass.PermanentWater
                    : v > 1.0 ? LandCoverClass.TreeCover
                    : v > 0.0 ? LandCoverClass.Shrubland
                    : v > -1.6 ? LandCoverClass.Grassland
                    : LandCoverClass.BareOrSparse;
            }
            return Task.FromResult(classes);
        }

        private static (double X, double Y) ToMeters(GeoPoint p) =>
            (p.Longitude * MetersPerDegree * Math.Cos(p.Latitude * Math.PI / 180.0),
             p.Latitude * MetersPerDegree);
    }
}

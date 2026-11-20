namespace FireSim.Terrain.Geo
{
    /// <summary>
    /// Maps grid coordinates to geographic positions for a <see cref="GridRequest"/>.
    /// <para>
    /// Convention (same as <c>GridMap.Cells[x, y]</c>): x grows east, y grows south,
    /// so cell (0, 0) is the north-west corner and row y = 0 is the top/north edge.
    /// </para>
    /// <para>
    /// Uses a local flat-earth projection on the WGS84 ellipsoid: north offsets use the meridional
    /// radius at the centre latitude, east offsets use the prime-vertical radius at each point's own
    /// latitude. Neighbouring cell centres are therefore <c>CellSizeMeters</c> apart to well
    /// under 0.1 % across the whole grid, which is what the fire engine relies on.
    /// </para>
    /// </summary>
    public sealed class GridGeometry
    {
        private const double SemiMajorAxis = 6_378_137.0;          // WGS84 a
        private const double EccentricitySquared = 6.69437999014e-3; // WGS84 e²

        private readonly double _metersPerDegreeLat;

        public GridRequest Request { get; }
        public int Width => Request.Width;
        public int Height => Request.Height;
        public float CellSizeMeters => Request.CellSizeMeters;
        public GeoPoint Center => Request.Center;

        public GridGeometry(GridRequest request)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
            double phi = DegToRad(request.Center.Latitude);
            double s = 1 - EccentricitySquared * Math.Sin(phi) * Math.Sin(phi);
            double meridionalRadius = SemiMajorAxis * (1 - EccentricitySquared) / Math.Pow(s, 1.5);
            _metersPerDegreeLat = meridionalRadius * Math.PI / 180.0;
        }

        /// <summary>
        /// Position of a point given in fractional grid units measured from the north-west corner:
        /// (0, 0) is the NW corner of cell (0, 0), (x + 0.5, y + 0.5) is the centre of cell (x, y).
        /// </summary>
        public GeoPoint GetPoint(double gridX, double gridY)
        {
            double eastMeters = (gridX - Width / 2.0) * CellSizeMeters;
            double northMeters = (Height / 2.0 - gridY) * CellSizeMeters;

            double lat = Center.Latitude + northMeters / _metersPerDegreeLat;
            double lon = Center.Longitude + eastMeters / MetersPerDegreeLon(lat);
            return new GeoPoint(lat, NormalizeLongitude(lon));
        }

        public GeoPoint GetCellCenter(int x, int y) => GetPoint(x + 0.5, y + 0.5);

        public GeoPoint NorthWest => GetPoint(0, 0);
        public GeoPoint NorthEast => GetPoint(Width, 0);
        public GeoPoint SouthWest => GetPoint(0, Height);
        public GeoPoint SouthEast => GetPoint(Width, Height);

        /// <summary>
        /// All cell centres in row-major order: index = y * Width + x.
        /// </summary>
        public GeoPoint[] GetCellCenters()
        {
            var points = new GeoPoint[Width * Height];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    points[y * Width + x] = GetCellCenter(x, y);
            return points;
        }

        private static double MetersPerDegreeLon(double latitudeDegrees)
        {
            double phi = DegToRad(latitudeDegrees);
            double primeVerticalRadius = SemiMajorAxis / Math.Sqrt(1 - EccentricitySquared * Math.Sin(phi) * Math.Sin(phi));
            return primeVerticalRadius * Math.Cos(phi) * Math.PI / 180.0;
        }

        private static double NormalizeLongitude(double lon)
        {
            if (lon > 180) return lon - 360;
            if (lon < -180) return lon + 360;
            return lon;
        }

        private static double DegToRad(double deg) => deg * Math.PI / 180.0;
    }
}

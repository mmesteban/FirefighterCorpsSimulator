namespace FireSim.Terrain.Geo
{
    /// <summary>
    /// What the user selected: a centre point, a grid size in cells and a cell size in metres.
    /// </summary>
    public sealed record GridRequest
    {
        /// <summary>Largest allowed grid side, in cells. Keeps per-tick full-grid passes affordable.</summary>
        public const int MaxCellsPerSide = 1000;

        /// <summary>
        /// Largest allowed grid side, in metres. The local flat-earth projection used by
        /// <see cref="GridGeometry"/> stays well under a cell of error below this.
        /// </summary>
        public const double MaxExtentMeters = 50_000;

        public GeoPoint Center { get; }
        public int Width { get; }
        public int Height { get; }
        public float CellSizeMeters { get; }

        public GridRequest(GeoPoint center, int width, int height, float cellSizeMeters)
        {
            if (!double.IsFinite(center.Latitude) || center.Latitude is < -85 or > 85)
                throw new ArgumentOutOfRangeException(nameof(center), "Latitude must be between -85 and 85 degrees.");
            if (!double.IsFinite(center.Longitude) || center.Longitude is < -180 or > 180)
                throw new ArgumentOutOfRangeException(nameof(center), "Longitude must be between -180 and 180 degrees.");
            if (width is < 1 or > MaxCellsPerSide)
                throw new ArgumentOutOfRangeException(nameof(width), $"Width must be between 1 and {MaxCellsPerSide} cells.");
            if (height is < 1 or > MaxCellsPerSide)
                throw new ArgumentOutOfRangeException(nameof(height), $"Height must be between 1 and {MaxCellsPerSide} cells.");
            if (!float.IsFinite(cellSizeMeters) || cellSizeMeters <= 0)
                throw new ArgumentOutOfRangeException(nameof(cellSizeMeters), "Cell size must be a positive number of metres.");
            if (Math.Max(width, height) * (double)cellSizeMeters > MaxExtentMeters)
                throw new ArgumentOutOfRangeException(nameof(cellSizeMeters), $"Grid extent must not exceed {MaxExtentMeters / 1000} km per side.");

            Center = center;
            Width = width;
            Height = height;
            CellSizeMeters = cellSizeMeters;
        }
    }
}

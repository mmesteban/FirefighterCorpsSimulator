namespace FireSim.Api
{
    /// <summary>Settings bound from the "FireSim" configuration section.</summary>
    public sealed class ApiOptions
    {
        public const string SectionName = "FireSim";

        /// <summary>Disk cache for downloaded DEM / land-cover tiles. Null or empty: a folder under the system temp dir.</summary>
        public string? TerrainCacheDirectory { get; set; }

        /// <summary>Generated grids are dropped after this long without being used.</summary>
        public int GridIdleMinutes { get; set; } = 60;

        /// <summary>Simulations are dropped after this long without being used.</summary>
        public int SimulationIdleMinutes { get; set; } = 60;

        /// <summary>Most grids / simulations kept in memory at once; the least recently used is evicted beyond this.</summary>
        public int MaxStoredGrids { get; set; } = 20;
        public int MaxStoredSimulations { get; set; } = 20;

        /// <summary>Most ticks a single step request may advance.</summary>
        public int MaxTicksPerStep { get; set; } = 100;

        /// <summary>Browser origins allowed to call the API (e.g. the Vite dev server).</summary>
        public string[] AllowedOrigins { get; set; } = ["http://localhost:5173"];

        public string ResolveTerrainCacheDirectory() =>
            string.IsNullOrWhiteSpace(TerrainCacheDirectory)
                ? Path.Combine(Path.GetTempPath(), "FireSim", "terrain-cache")
                : TerrainCacheDirectory;
    }
}

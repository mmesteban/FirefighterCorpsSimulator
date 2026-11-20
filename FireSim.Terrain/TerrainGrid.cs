using FireSim.Core.Factories;
using FireSim.Core.Models;
using FireSim.Terrain.Geo;
using FireSim.Terrain.LandCover;

namespace FireSim.Terrain
{
    /// <summary>
    /// A generated terrain grid: heights, land cover and the fuel ids derived from it.
    /// All arrays are indexed [x, y] with the same convention as <c>GridMap.Cells</c>
    /// (x east, y south, (0, 0) = north-west corner); see <see cref="GridGeometry"/>.
    /// </summary>
    public sealed class TerrainGrid
    {
        public GridGeometry Geometry { get; }
        public float[,] Heights { get; }
        public LandCoverClass[,] LandCover { get; }
        public string[,] FuelIds { get; }
        public TerrainResolution Resolution { get; }

        public int Width => Geometry.Width;
        public int Height => Geometry.Height;
        public float CellSizeMeters => Geometry.CellSizeMeters;

        public TerrainGrid(GridGeometry geometry, float[,] heights, LandCoverClass[,] landCover, string[,] fuelIds,
            TerrainResolution resolution)
        {
            Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
            Heights = CheckSize(heights, geometry, nameof(heights));
            LandCover = CheckSize(landCover, geometry, nameof(landCover));
            FuelIds = CheckSize(fuelIds, geometry, nameof(fuelIds));
            Resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
        }

        /// <summary>Creates a ready-to-run simulation on this terrain.</summary>
        public Simulation ToSimulation(WeatherState? weather = null) =>
            ScenarioFactory.CreateFromGrid(Heights, FuelIds, CellSizeMeters, weather);

        private static T[,] CheckSize<T>(T[,] array, GridGeometry geometry, string name)
        {
            ArgumentNullException.ThrowIfNull(array, name);
            if (array.GetLength(0) != geometry.Width || array.GetLength(1) != geometry.Height)
                throw new ArgumentException($"{name} must be {geometry.Width}x{geometry.Height}.", name);
            return array;
        }
    }
}

using FireSim.Core.Models;
using FireSim.Core.Enums;
using FireSim.Core.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FireSim.Core.Factories
{
    /// <summary>
    /// Factroy class for creating simulation scenarios.
    /// </summary>
    public static class ScenarioFactory
    {

        /// <summary>
        /// Creates a flat grassland scenario with a 100x100 grid map, all cells set to grass vegetation and height 0, and default weather conditions.
        /// </summary>
        /// <returns></returns>
        public static Simulation CreateFlatGrassland(int xSize, int ySize, float windSpeed = 0, float windDirectionDegrees = 0, float cellSizeMeters = GridMap.DefaultCellSizeMeters)
        {
            var map = new GridMap(xSize, ySize, cellSizeMeters);

            foreach (var cell in map.Cells)
            {
                cell.Fuel = FuelCatalog.Grass;
                cell.Height = 0;
            }
            map.RecomputeHeightStats();

            var weather = new WeatherState();
            weather.WindSpeed = windSpeed;
            weather.WindDirectionDegrees = windDirectionDegrees;

            var simulation = new Simulation(map, weather);
            ApplyEquilibriumMoisture(simulation);
            return simulation;
        }

        // DEBUGGING and testing how well slope and height is implmented
        /// <summary>
        /// Creates a grass map whose height rises uniformly from left (x = 0) to right.
        /// </summary>
        /// <param name="risePerCell">Height gained per column, in metres.</param>
        /// <param name="cellSizeMeters">Side length of a cell in metres.</param>
        public static Simulation CreateSlopeScenario(int xSize, int ySize, float windSpeed = 0, float windDirectionDegrees = 0, float risePerCell = 10f, float cellSizeMeters = GridMap.DefaultCellSizeMeters)
        {
            var map = new GridMap(xSize, ySize, cellSizeMeters);

            foreach (var cell in map.Cells)
            {
                cell.Fuel = FuelCatalog.Grass;
                cell.Height = 0;
            }

            for (int i = 0; i < map.Width; i++)
            {
                for (int j = 0; j < map.Height; j++)
                {
                    map.Cells[i, j].Height = i * risePerCell;
                    map.Cells[i, j].Fuel = FuelCatalog.Grass;
                }
            }
            map.RecomputeHeightStats();

            var weather = new WeatherState();
            weather.WindSpeed = windSpeed;
            weather.WindDirectionDegrees = windDirectionDegrees;

            var simulation = new Simulation(map, weather);
            ApplyEquilibriumMoisture(simulation);
            return simulation;

        }


        /// <summary>
        /// Builds a simulation from an externally supplied grid (e.g. real terrain fetched from DEM and
        /// land-cover data). Both arrays are indexed [x, y] (width first, y = 0 is the top/north row)
        /// and must have the same dimensions. Fuel ids are resolved through <see cref="FuelCatalog"/>.
        /// </summary>
        /// <param name="heights">Terrain height of each cell, in metres.</param>
        /// <param name="fuelIds">FuelCatalog id of each cell (case-insensitive).</param>
        /// <param name="cellSizeMeters">Side length of a cell in metres.</param>
        /// <param name="weather">Weather to use; defaults to <see cref="WeatherState()"/> if null.</param>
        public static Simulation CreateFromGrid(float[,] heights, string[,] fuelIds, float cellSizeMeters, WeatherState? weather = null)
        {
            ArgumentNullException.ThrowIfNull(heights);
            ArgumentNullException.ThrowIfNull(fuelIds);

            int width = heights.GetLength(0);
            int height = heights.GetLength(1);
            if (width == 0 || height == 0)
                throw new ArgumentException("Grid must have at least one cell.", nameof(heights));
            if (fuelIds.GetLength(0) != width || fuelIds.GetLength(1) != height)
                throw new ArgumentException("Heights and fuel ids must have the same dimensions.", nameof(fuelIds));

            var map = new GridMap(width, height, cellSizeMeters);

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    string id = fuelIds[x, y];
                    if (!FuelCatalog.TryGet(id, out var fuel))
                        throw new ArgumentException($"Unknown fuel id '{id}' at ({x},{y}).", nameof(fuelIds));

                    map.Cells[x, y].Height = heights[x, y];
                    map.Cells[x, y].Fuel = fuel;
                }
            }
            map.RecomputeHeightStats();

            var simulation = new Simulation(map, weather ?? new WeatherState());
            ApplyEquilibriumMoisture(simulation);
            return simulation;
        }

        /// <summary>
        /// Sets every cell's starting fuel moisture to max(weather equilibrium, ground wetness).
        /// Call after changing the weather or ground moisture before the simulation runs.
        /// </summary>
        public static void ApplyEquilibriumMoisture(Simulation simulation)
        {
            float equilibrium = MoistureCalculator.GetEquilibriumMoisture(
                simulation.Weather.Temperature,
                simulation.Weather.Humidity);

            foreach (var cell in simulation.Map.Cells)
            {
                cell.Moisture = MathF.Max(equilibrium, cell.GroundMoisture);
            }
        }

        // DEBUGGING and testing how well moisture is implmented
        /// <summary>
        /// Sets a uniform starting fuel moisture. It is only a starting value:
        /// fuels then drift toward the weather equilibrium with their time lag.
        /// </summary>
        public static void SetUniformMoisture(Simulation simulation, float moisture)
        {
            foreach (var cell in simulation.Map.Cells)
            {
                cell.Moisture = moisture;
            }
        }

        /// <summary>
        /// Makes a rectangle of wet ground (inclusive bounds): sets both the static GroundMoisture
        /// and the current fuel moisture, so the area stays wet whatever the weather.
        /// </summary>
        public static void SetMoistureBarrier(Simulation simulation, float moisture, int startX, int endX, int startY, int endY)
        {
            for (int i = startX; i <= endX; i++)
            {
                for (int j = startY; j <= endY; j++)
                {
                    simulation.Map.Cells[i, j].GroundMoisture = moisture;
                    simulation.Map.Cells[i, j].Moisture = moisture;
                }
            }
        }

        /// <summary>
        /// Assigns a fuel type to a rectangular patch of cells (inclusive bounds).
        /// Call before igniting: it resets the patch's fuel load.
        /// </summary>
        public static void SetFuelPatch(Simulation simulation, FuelDefinition fuel, int startX, int endX, int startY, int endY)
        {
            for (int i = startX; i <= endX; i++)
            {
                for (int j = startY; j <= endY; j++)
                {
                    simulation.Map.Cells[i, j].Fuel = fuel;
                }
            }
        }

    }
}

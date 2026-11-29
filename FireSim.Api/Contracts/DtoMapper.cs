using FireSim.Api.Services;
using FireSim.Core.Enums;
using FireSim.Core.Models;
using FireSim.Terrain.Geo;

namespace FireSim.Api.Contracts
{
    internal static class DtoMapper
    {
        public static GeoPointDto ToDto(this GeoPoint p) => new(p.Latitude, p.Longitude);

        public static GridResponse ToResponse(this StoredGrid stored, string id)
        {
            var grid = stored.Grid;
            var g = grid.Geometry;
            int w = grid.Width, h = grid.Height;

            var legend = new List<string>();
            var legendIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var fuel = new int[w * h];
            var heights = new float[w * h];
            float min = float.MaxValue, max = float.MinValue;

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    string fuelId = grid.FuelIds[x, y];
                    if (!legendIndex.TryGetValue(fuelId, out int f))
                    {
                        f = legend.Count;
                        legend.Add(fuelId);
                        legendIndex[fuelId] = f;
                    }
                    fuel[i] = f;
                    float height = MathF.Round(grid.Heights[x, y], 2);
                    heights[i] = height;
                    min = MathF.Min(min, height);
                    max = MathF.Max(max, height);
                }

            var r = grid.Resolution;
            return new GridResponse(
                id, stored.Source, w, h, grid.CellSizeMeters,
                new GridBoundsDto(g.Center.ToDto(), g.NorthWest.ToDto(), g.NorthEast.ToDto(), g.SouthEast.ToDto(), g.SouthWest.ToDto()),
                new ResolutionDto(r.CellSizeMeters, r.ElevationMeters, r.LandCoverMeters, r.LandCoverSamplesPerAxis,
                    r.CellsFinerThanElevation, r.CellsFinerThanLandCover),
                min, max, legend.ToArray(), fuel, heights, TerrainService.AttributionFor(stored.Source));
        }

        public static FuelDto ToDto(this FuelDefinition f) => new(
            f.Id, f.DisplayName, $"#{f.Color.R:x2}{f.Color.G:x2}{f.Color.B:x2}", f.Symbol.ToString(), f.IsBurnable,
            f.FuelLoad, float.IsFinite(f.IgnitionThreshold) ? f.IgnitionThreshold : null, f.MoistureOfExtinction);

        public static string[] FireStateNames { get; } = Enum.GetNames<FireState>();

        public static SimulationResponse ToResponse(this SimulationSession session, string id, FrameDto frame)
        {
            var sim = session.Simulation;
            return new SimulationResponse(id, session.GridId, sim.Map.Width, sim.Map.Height, sim.Map.CellSizeMeters,
                sim.CurrentTick, sim.ElapsedTime.TotalSeconds, session.Weather, session.ComputeStats(), FireStateNames, frame);
        }
    }
}

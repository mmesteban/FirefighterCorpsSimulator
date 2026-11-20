using FireSim.Core.Models;
using FireSim.Terrain;
using FireSim.Terrain.Geo;
using FireSim.Terrain.LandCover;
using FireSim.Terrain.Sources;

namespace FireSim.Tests.Terrain
{
    public class TerrainGridBuilderTests
    {
        /// <summary>Height = latitude * 1000 (higher to the north); land cover split at a longitude.</summary>
        private sealed class FakeSources : IElevationSource, ILandCoverSource
        {
            public double SplitLongitude { get; init; }
            public double ElevationResolutionMeters { get; init; } = 30;
            public double LandCoverResolutionMeters { get; init; } = 30;
            public int LandCoverPointsRequested { get; private set; }

            public Task<float[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default) =>
                Task.FromResult(points.Select(p => (float)(p.Latitude * 1000)).ToArray());

            public Task<LandCoverClass[]> GetLandCoverAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
            {
                LandCoverPointsRequested += points.Count;
                return Task.FromResult(points.Select(p => p.Longitude < SplitLongitude ? LandCoverClass.TreeCover : LandCoverClass.PermanentWater).ToArray());
            }
        }

        [Fact]
        public async Task Builds_grid_with_engine_orientation()
        {
            var request = new GridRequest(new GeoPoint(40, -4), 6, 4, 100);
            var fake = new FakeSources { SplitLongitude = -4 };
            var grid = await new TerrainGridBuilder(fake, fake).BuildAsync(request);

            Assert.Equal(6, grid.Heights.GetLength(0));
            Assert.Equal(4, grid.Heights.GetLength(1));
            Assert.True(grid.Heights[0, 0] > grid.Heights[0, 3]); // y = 0 is north
            Assert.Equal(FuelCatalog.PineForest.Id, grid.FuelIds[0, 0]); // west half
            Assert.Equal(FuelCatalog.Water.Id, grid.FuelIds[5, 0]);      // east half
        }

        [Fact]
        public async Task Land_cover_uses_majority_inside_each_cell()
        {
            var request = new GridRequest(new GeoPoint(0, 0), 3, 1, 90);
            var geometry = new GridGeometry(request);
            // Split one third of the way into the middle cell: 1 of its 3 sample columns is forest.
            double split = geometry.GetPoint(1 + 1.0 / 3, 0.5).Longitude;
            var fake = new FakeSources { SplitLongitude = split };

            var grid = await new TerrainGridBuilder(fake, fake).BuildAsync(request);

            Assert.Equal(LandCoverClass.TreeCover, grid.LandCover[0, 0]);
            Assert.Equal(LandCoverClass.PermanentWater, grid.LandCover[1, 0]);
            Assert.Equal(LandCoverClass.PermanentWater, grid.LandCover[2, 0]);
        }

        [Theory]
        [InlineData(1, 10, 1)]
        [InlineData(5, 10, 1)]
        [InlineData(10, 10, 1)]
        [InlineData(11, 10, 2)]
        [InlineData(30, 10, 3)]
        [InlineData(45, 10, 5)]
        [InlineData(100, 10, 5)]  // capped
        [InlineData(30, 30, 1)]
        [InlineData(30, 0, 1)]    // unknown resolution: centre only
        public void Adaptive_samples_follow_cell_over_source_resolution(double cell, double source, int expected)
        {
            Assert.Equal(expected, TerrainGridBuilder.GetAdaptiveSamplesPerAxis(cell, source));
        }

        [Theory]
        [InlineData(1f, 1)]
        [InlineData(5f, 1)]
        [InlineData(30f, 9)]
        [InlineData(60f, 25)]
        public async Task Land_cover_sample_count_adapts_to_cell_size(float cellSize, int samplesPerCell)
        {
            var fake = new FakeSources { LandCoverResolutionMeters = 10 };
            var grid = await new TerrainGridBuilder(fake, fake).BuildAsync(new GridRequest(new GeoPoint(40, -4), 20, 10, cellSize));

            Assert.Equal(200 * samplesPerCell, fake.LandCoverPointsRequested);
            Assert.Equal((int)Math.Sqrt(samplesPerCell), grid.Resolution.LandCoverSamplesPerAxis);
        }

        [Fact]
        public async Task Fixed_sample_count_overrides_adaptive()
        {
            var fake = new FakeSources { LandCoverResolutionMeters = 10 };
            var builder = new TerrainGridBuilder(fake, fake) { LandCoverSamplesPerAxis = 2 };
            await builder.BuildAsync(new GridRequest(new GeoPoint(40, -4), 5, 5, 1));

            Assert.Equal(25 * 4, fake.LandCoverPointsRequested);
        }

        [Fact]
        public async Task Grid_reports_source_resolution()
        {
            var fake = new FakeSources { ElevationResolutionMeters = 30, LandCoverResolutionMeters = 10 };
            var builder = new TerrainGridBuilder(fake, fake);

            var fine = await builder.BuildAsync(new GridRequest(new GeoPoint(40, -4), 4, 4, 5));
            Assert.Equal(new TerrainResolution(5, 30, 10, 1), fine.Resolution);
            Assert.True(fine.Resolution.CellsFinerThanElevation);
            Assert.True(fine.Resolution.CellsFinerThanLandCover);

            var medium = await builder.BuildAsync(new GridRequest(new GeoPoint(40, -4), 4, 4, 20));
            Assert.True(medium.Resolution.CellsFinerThanElevation);
            Assert.False(medium.Resolution.CellsFinerThanLandCover);

            var coarse = await builder.BuildAsync(new GridRequest(new GeoPoint(40, -4), 4, 4, 30));
            Assert.False(coarse.Resolution.CellsFinerThanElevation);
        }

        [Fact]
        public async Task One_metre_cells_repeat_source_pixels_without_inventing_detail()
        {
            // Synthetic land cover queried at 1 m must equal a direct query at each cell centre.
            var synthetic = new SyntheticTerrainSource();
            var request = new GridRequest(new GeoPoint(40, -4), 50, 50, 1);
            var grid = await new TerrainGridBuilder(synthetic, synthetic).BuildAsync(request);

            var centers = new GridGeometry(request).GetCellCenters();
            var direct = await synthetic.GetLandCoverAsync(centers);
            for (int y = 0; y < 50; y++)
                for (int x = 0; x < 50; x++)
                    Assert.Equal(direct[y * 50 + x], grid.LandCover[x, y]);
        }

        [Fact]
        public void Majority_ties_prefer_the_centre_sample()
        {
            var t = LandCoverClass.TreeCover; var g = LandCoverClass.Grassland; var s = LandCoverClass.Shrubland;
            LandCoverClass[] samples = { t, t, g, g, s, s, t, g, s }; // 3 of each, centre (index 4) = shrub
            Assert.Equal(s, TerrainGridBuilder.MostFrequent(samples, 3));
        }

        [Fact]
        public async Task Grid_converts_to_a_runnable_simulation()
        {
            var grid = await TerrainGridBuilder.CreateSynthetic().BuildAsync(new GridRequest(new GeoPoint(40, -4), 30, 20, 30));
            var sim = grid.ToSimulation(new WeatherState(10, 0, 30, 20));

            Assert.Equal(30, sim.Map.Width);
            Assert.Equal(grid.Heights[7, 3], sim.Map.Cells[7, 3].Height);
            Assert.Equal(grid.FuelIds[7, 3], sim.Map.Cells[7, 3].Fuel.Id);
            Assert.True(sim.Map.MaxHeight > sim.Map.MinHeight);

            sim.AdvanceTick(); // engine runs on real-world-shaped input
            Assert.Equal(1, sim.CurrentTick);
        }

        [Fact]
        public void Fuel_mapper_defaults_and_overrides()
        {
            var mapper = new LandCoverFuelMapper(new Dictionary<LandCoverClass, string> { [LandCoverClass.BuiltUp] = "grass" });

            Assert.Equal(FuelCatalog.PineForest.Id, mapper.GetFuelId(LandCoverClass.TreeCover));
            Assert.Equal("grass", mapper.GetFuelId(LandCoverClass.BuiltUp));
            Assert.Equal(FuelCatalog.Rock.Id, mapper.GetFuelId((LandCoverClass)123));
            Assert.Throws<ArgumentException>(() =>
                new LandCoverFuelMapper(new Dictionary<LandCoverClass, string> { [LandCoverClass.Cropland] = "no_such_fuel" }));
        }

        [Theory]
        [InlineData(10, LandCoverClass.TreeCover)]
        [InlineData(95, LandCoverClass.Mangroves)]
        [InlineData(0, LandCoverClass.Unknown)]
        [InlineData(15, LandCoverClass.Unknown)]
        [InlineData(300, LandCoverClass.Unknown)]
        public void Raw_land_cover_values_convert(int raw, LandCoverClass expected)
        {
            Assert.Equal(expected, LandCoverClassExtensions.FromRaw(raw));
        }
    }
}

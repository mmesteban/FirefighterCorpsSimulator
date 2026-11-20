using FireSim.Core.Factories;
using FireSim.Core.Models;

namespace FireSim.Tests.Core
{
    public class ScenarioFactoryTests
    {
        [Fact]
        public void CreateFromGrid_copies_heights_and_fuels()
        {
            var heights = new float[,] { { 10, 20 }, { 30, 40 }, { 50, 60 } }; // [x, y], 3 x 2
            var fuels = new string[,] { { "grass", "shrub" }, { "PINE_FOREST", "rock" }, { "water", "grass" } };

            var sim = ScenarioFactory.CreateFromGrid(heights, fuels, 25f);

            Assert.Equal(3, sim.Map.Width);
            Assert.Equal(2, sim.Map.Height);
            Assert.Equal(25f, sim.Map.CellSizeMeters);
            Assert.Equal(40f, sim.Map.Cells[1, 1].Height);
            Assert.Same(FuelCatalog.PineForest, sim.Map.Cells[1, 0].Fuel);
            Assert.Equal(FuelCatalog.PineForest.FuelLoad, sim.Map.Cells[1, 0].RemainingFuel);
            Assert.Equal(10f, sim.Map.MinHeight);
            Assert.Equal(60f, sim.Map.MaxHeight);
        }

        [Fact]
        public void CreateFromGrid_rejects_bad_input()
        {
            Assert.Throws<ArgumentException>(() =>
                ScenarioFactory.CreateFromGrid(new float[2, 2], new string[2, 3], 30f));
            Assert.Throws<ArgumentException>(() =>
                ScenarioFactory.CreateFromGrid(new float[1, 1], new[,] { { "lava" } }, 30f));
        }
    }
}

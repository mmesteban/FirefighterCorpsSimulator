using FireSim.ConsoleUI;

namespace FireSim.Tests.Console
{
    public class OverlayCycleTests
    {
        [Fact]
        public void C_cycles_forward_through_every_mode_and_wraps()
        {
            var seen = new List<OverlayMode>();
            var mode = OverlayMode.Fire;
            for (int i = 0; i < ConsoleRenderer.CycleOrder.Length; i++)
            {
                seen.Add(mode);
                mode = ConsoleRenderer.Cycle(mode, 1);
            }

            Assert.Equal(OverlayMode.Fire, mode); // wrapped around
            Assert.Equal(Enum.GetValues<OverlayMode>().OrderBy(m => m), seen.OrderBy(m => m));
            Assert.Equal(OverlayMode.Vegetation, ConsoleRenderer.Cycle(OverlayMode.Fire, 1));
        }

        [Fact]
        public void Shift_C_cycles_backward_and_wraps()
        {
            Assert.Equal(OverlayMode.Heatmap, ConsoleRenderer.Cycle(OverlayMode.Fire, -1));
            Assert.Equal(OverlayMode.Height, ConsoleRenderer.Cycle(OverlayMode.Moisture, -1));
        }
    }
}

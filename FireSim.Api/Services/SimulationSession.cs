using FireSim.Api.Contracts;
using FireSim.Core.Enums;
using FireSim.Core.Models;

namespace FireSim.Api.Services
{
    /// <summary>
    /// One running simulation plus the cell state last sent to its client, so updates can be sent as deltas.
    /// <see cref="Simulation"/> is not thread-safe: every access goes through <see cref="Gate"/>.
    /// Each session is meant to have one consumer; taking a full frame resets the delta baseline.
    /// </summary>
    public sealed class SimulationSession
    {
        /// <summary>Heat changes smaller than this are not worth sending.</summary>
        public const float HeatEpsilon = 0.05f;

        private readonly int[] _sentStates;
        private readonly float[] _sentHeat;
        private long _sentTick;

        public string GridId { get; }
        public Simulation Simulation { get; }
        public WeatherDto Weather { get; }
        public object Gate { get; } = new();

        public SimulationSession(string gridId, Simulation simulation, WeatherDto weather)
        {
            GridId = gridId;
            Simulation = simulation;
            Weather = weather;
            int n = simulation.Map.Width * simulation.Map.Height;
            _sentStates = new int[n];
            _sentHeat = new float[n];
            CaptureFrame(); // baseline = initial state
        }

        /// <summary>Full state of every cell; becomes the new delta baseline. Call inside <see cref="Gate"/>.</summary>
        public FrameDto CaptureFrame()
        {
            var map = Simulation.Map;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var cell = map.Cells[x, y];
                    int i = y * map.Width + x;
                    _sentStates[i] = (int)cell.FireState;
                    _sentHeat[i] = Round(cell.Heat);
                }
            _sentTick = Simulation.CurrentTick;
            return new FrameDto((int[])_sentStates.Clone(), (float[])_sentHeat.Clone());
        }

        /// <summary>Cells changed since the last frame or delta; becomes the new baseline. Call inside <see cref="Gate"/>.</summary>
        public FrameDeltaResponse CaptureDelta(string simulationId, CellRef[]? ignored = null)
        {
            var map = Simulation.Map;
            var indices = new List<int>();
            var states = new List<int>();
            var heat = new List<float>();

            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var cell = map.Cells[x, y];
                    int i = y * map.Width + x;
                    int state = (int)cell.FireState;
                    float h = Round(cell.Heat);
                    if (state == _sentStates[i] && MathF.Abs(h - _sentHeat[i]) < HeatEpsilon)
                        continue;

                    _sentStates[i] = state;
                    _sentHeat[i] = h;
                    indices.Add(i);
                    states.Add(state);
                    heat.Add(h);
                }

            long fromTick = _sentTick;
            _sentTick = Simulation.CurrentTick;
            var stats = ComputeStats();
            return new FrameDeltaResponse(simulationId, fromTick, Simulation.CurrentTick, Simulation.ElapsedTime.TotalSeconds,
                stats, stats.Burning > 0 || stats.Heating > 0, indices.ToArray(), states.ToArray(), heat.ToArray(), ignored);
        }

        public SimulationStatsDto ComputeStats()
        {
            int unburned = 0, heating = 0, burning = 0, cooling = 0, burned = 0;
            foreach (var cell in Simulation.Map.Cells)
            {
                switch (cell.FireState)
                {
                    case FireState.Unburned: unburned++; break;
                    case FireState.Heating: heating++; break;
                    case FireState.Burning: burning++; break;
                    case FireState.Cooling: cooling++; break;
                    case FireState.Burned: burned++; break;
                }
            }
            double cellArea = (double)Simulation.Map.CellSizeMeters * Simulation.Map.CellSizeMeters;
            return new SimulationStatsDto(unburned, heating, burning, cooling, burned, burned * cellArea / 10_000.0);
        }

        private static float Round(float heat) => MathF.Round(heat, 2);
    }
}

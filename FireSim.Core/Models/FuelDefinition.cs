namespace FireSim.Core.Models
{
    /// <summary>
    /// Describes how one vegetation / terrain type behaves in the fire model and how it is displayed.
    /// Instances are stored in <see cref="FuelCatalog"/>.
    /// </summary>
    public sealed record FuelDefinition
    {
        /// <summary>Unique, case-insensitive key (e.g. "grass").</summary>
        public required string Id { get; init; }
        public required string DisplayName { get; init; }

        /// <summary>Character used by the vegetation view in the console.</summary>
        public char Symbol { get; init; } = '?';
        public DisplayColor Color { get; init; } = new(255, 255, 255);

        /// <summary>Initial fuel per cell. A value of 0 makes the type non-burnable.</summary>
        public float FuelLoad { get; init; }
        /// <summary>Fuel consumed per tick while burning.</summary>
        public float FuelConsumptionPerTick { get; init; }
        /// <summary>Base heat a burning cell of this type pushes to each neighbour per tick.</summary>
        public float HeatOutputPerTick { get; init; }
        /// <summary>Accumulated heat at which a heating cell ignites.</summary>
        public float IgnitionThreshold { get; init; } = float.PositiveInfinity;
        /// <summary>Moisture (0-1) at or above which the cell can no longer receive heat or ignite.</summary>
        public float MoistureOfExtinction { get; init; }
        /// <summary>
        /// Dead-fuel time lag in hours: how fast the fuel's moisture follows the weather
        /// (1 h fine fuels, 10 h, 100 h heavy fuels). 0 = moisture never responds.
        /// </summary>
        public float MoistureTimeLagHours { get; init; }

        public bool IsBurnable => FuelLoad > 0;
    }
}

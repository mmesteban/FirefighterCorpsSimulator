namespace FireSim.Core.Models
{
    /// <summary>
    /// Static catalog of every vegetation / terrain type known to the simulator.
    /// Built-in types are registered at start-up. New types (e.g. from a land-cover mapper)
    /// can be added at runtime through <see cref="Register"/>.
    /// </summary>
    public static class FuelCatalog
    {
        private static readonly Dictionary<string, FuelDefinition> _fuels = new(StringComparer.OrdinalIgnoreCase);

        #region Built-in types
        public static FuelDefinition Grass { get; } = new()
        {
            Id = "grass",
            DisplayName = "Grass",
            Symbol = ',',
            Color = new(124, 200, 60),
            FuelLoad = 100,
            FuelConsumptionPerTick = 10,
            HeatOutputPerTick = 6,
            IgnitionThreshold = 20,
            MoistureOfExtinction = 0.8f,
            MoistureTimeLagHours = 1,
        };

        public static FuelDefinition Shrub { get; } = new()
        {
            Id = "shrub",
            DisplayName = "Shrub",
            Symbol = '%',
            Color = new(150, 160, 60),
            FuelLoad = 200,
            FuelConsumptionPerTick = 10,
            HeatOutputPerTick = 8,
            IgnitionThreshold = 30,
            MoistureOfExtinction = 0.7f,
            MoistureTimeLagHours = 10,
        };

        public static FuelDefinition PineForest { get; } = new()
        {
            Id = "pine_forest",
            DisplayName = "Pine forest",
            Symbol = 'T',
            Color = new(30, 110, 40),
            FuelLoad = 400,
            FuelConsumptionPerTick = 10,
            HeatOutputPerTick = 10,
            IgnitionThreshold = 40,
            MoistureOfExtinction = 0.6f,
            MoistureTimeLagHours = 100,
        };

        public static FuelDefinition Rock { get; } = new()
        {
            Id = "rock",
            DisplayName = "Rock",
            Symbol = '#',
            Color = new(150, 150, 150),
        };

        public static FuelDefinition Water { get; } = new()
        {
            Id = "water",
            DisplayName = "Water",
            Symbol = 'w',
            Color = new(0, 200, 255),
        };

        /// <summary>Fuel assigned to new cells when none is given.</summary>
        public static FuelDefinition Default => Grass;
        #endregion

        static FuelCatalog()
        {
            Register(Grass);
            Register(Shrub);
            Register(PineForest);
            Register(Rock);
            Register(Water);
        }

        #region Public API
        public static IReadOnlyCollection<FuelDefinition> All => _fuels.Values;

        public static FuelDefinition Get(string id) =>
            _fuels.TryGetValue(id, out var fuel)
                ? fuel
                : throw new KeyNotFoundException($"Unknown fuel type '{id}'.");

        public static bool TryGet(string id, out FuelDefinition fuel) =>
            _fuels.TryGetValue(id, out fuel!);

        /// <summary>Adds a new fuel type. Throws if a type with the same id already exists.</summary>
        public static void Register(FuelDefinition fuel)
        {
            ArgumentNullException.ThrowIfNull(fuel);
            if (!_fuels.TryAdd(fuel.Id, fuel))
                throw new ArgumentException($"A fuel type with id '{fuel.Id}' is already registered.", nameof(fuel));
        }
        #endregion
    }
}

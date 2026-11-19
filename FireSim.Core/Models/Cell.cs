using FireSim.Core.Enums;


namespace FireSim.Core.Models
{
    public class Cell
    {
        public int X { get; set; }
        public int Y { get; set; }
        public float Height { get; set; }
        /// <summary>
        /// Vegetation / terrain type of the cell. Setting it resets FuelLoad and RemainingFuel,
        /// so assign it while building the map, before the simulation runs.
        /// </summary>
        public FuelDefinition Fuel
        {
            get => _fuel;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _fuel = value;
                FuelLoad = value.FuelLoad;
                RemainingFuel = value.FuelLoad;
            }
        }
        private FuelDefinition _fuel = FuelCatalog.Default;
        /// <summary>
        /// Fuel moisture, normalised 0-1 (fuel moisture content / fibre saturation, see MoistureCalculator).
        /// 0 is totally dry, 1 is saturated. Changes every tick: it drifts toward
        /// max(weather equilibrium, GroundMoisture) with the fuel's time lag, and fire heat dries it.
        /// </summary>
        public float Moisture {get; set;}
        /// <summary>
        /// Static terrain / soil wetness, normalised 0-1 (river banks, marshes, wet valleys).
        /// Fuel moisture never relaxes below it, so wet ground stays wet whatever the weather.
        /// 0 = no ground contribution (weather only).
        /// </summary>
        public float GroundMoisture { get; set; }
        // TODO -> will need to set up a model for:
        //  - dew point
        //  - night recovery (needs a weather cycle)
        //  - fuel curing / live fuel moisture
        public float FuelLoad{get; set;}
        public float RemainingFuel{get; set;}
        public float Heat{get; set;}
        public FireState FireState{get; set;}
        /// <summary>
        /// Ignition time, for statistics.
        /// </summary>
        //TODO: Implement or delete
        public long IgniteTick { get; set; }
        public bool HasBurned => FireState == FireState.Burned;


        #region Constructor
        public Cell(int x, int y, FuelDefinition? fuel = null, float moisture = 0.2f)
        {
            X = x;
            Y = y;

            Fuel = fuel ?? FuelCatalog.Default;
            Moisture = moisture;
            FireState = FireState.Unburned;
        }
        #endregion

        #region Public Methods
        public override string ToString()
        {
            return $"({X},{Y}) {FireState}";
        }
        #endregion
    }
}




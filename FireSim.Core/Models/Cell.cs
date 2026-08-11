using FireSim.Core.Enums;


namespace FireSim.Core.Models
{
    public class Cell
    {
        public int X { get; set; }
        public int Y { get; set; }
        public float Height { get; set; }
        public VegetationType Vegetation{get; set;}
        /// <summary>
        /// Moisture is a float from 0 to 1 representing air and terrain moisture
        /// 0 is totally dry
        /// 1 is saturated.
        /// </summary>
        public float Moisture {get; set;} //Float >0 <1
        // TODO -> will need to set up a model for:
        //  - underground moisture
        //  - atmospheric moisture exchange
        //  - dew point
        //  - night recovery
        //  - fuel curing
        //  - Moisture modification by nearby fire or meteorology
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
        public Cell(int x, int y, VegetationType vegetationType = VegetationType.Grass,float moisture = 0.2f,float remainigFuel = 100f)
        {
            X = x;
            Y = y;

            Vegetation = vegetationType;
            Moisture = moisture;
            RemainingFuel = remainigFuel;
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




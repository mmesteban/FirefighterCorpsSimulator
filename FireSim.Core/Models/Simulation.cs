using FireSim.Core.Models;
using FireSim.Core.Services;
using FireSim.Core.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FireSim.Core.Models
{
    public class Simulation
    {
        //Debugging vars
        public float MaxWindFactorSeen=1;
        public float MinWindFactorSeen=1;

        private readonly FireEngine _fireEngine;
        public FireEngine FireEngine => _fireEngine;

        public long CurrentTick { get; private set; }

        /// <summary>
        /// Simulated time represented by one tick. Nominal for now: the fuel and heat constants
        /// are not yet calibrated against real rates of spread.
        /// </summary>
        public float TickDurationSeconds { get; set; } = 60f;
        public TimeSpan ElapsedTime => TimeSpan.FromSeconds(CurrentTick * (double)TickDurationSeconds);
        public GridMap Map { get; }
        public WeatherState Weather { get; } 

        #region constructor
        public Simulation(GridMap map, WeatherState weather)
        {
            Map = map;
            Weather = weather;
            _fireEngine = new FireEngine();
        }

        #endregion

        #region public methods
        public void AdvanceTick()
        {
            CurrentTick++;
            _fireEngine.Step(this);
        }

        public int GetBurningCells() 
        { 
            return Map.Cells.Cast<Cell>().Count(c => c.FireState == FireState.Burning); 
        }

        public int GetBurnedCells()
        {
            return Map.Cells.Cast<Cell>().Count(c => c.FireState == FireState.Burned);
        }

        public int GetHeatingCells()
        {
            return Map.Cells.Cast<Cell>().Count(c => c.FireState == FireState.Heating);
        }

        public int GetCoolingCells()
        {
            return Map.Cells.Cast<Cell>().Count(c => c.FireState == FireState.Cooling);
        }

        #endregion

    }
}

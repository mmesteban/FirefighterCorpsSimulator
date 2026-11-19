using FireSim.Core.Enums;
using FireSim.Core.Models;


namespace FireSim.Core.Services
{

    public class FireEngine
    {
        #region Public Methods
        public void Ignite(Cell cell)
        {
            if (!cell.Fuel.IsBurnable)
                return;

            cell.FireState = FireState.Burning;
            cell.Heat = 100;
        }

        public void Step(Simulation simulation)
        {
            ApplyHeatTransfer(simulation); //Apply heat reduction and increase to cells

            IgniteCells(simulation); //Set fires if cell heat is larger than threshold
            ConsumeFuel(simulation); //Consume fuel for burning cells and set them to burned if fuel is depleted
        }
        #endregion

        #region private methods
        private void ApplyHeatTransfer(Simulation simulation)
        {
            var map = simulation.Map;

            var heatUpdates = new Dictionary<Cell, float>();

            //Loop all the cells and apply heat transfer from burning cells to their neighbors
            for (int x = 0; x < map.Width; x++)
            {
                for (int y = 0; y < map.Height; y++)
                {
                    var cell =
                        map.GetCell(x, y);


                    if (cell.FireState != FireState.Burning
                         /*|| cell.FireState == FireState.Burned*/)
                        continue;

                    foreach (var neighbour in map.GetNeighbours(x, y))
                    {
                        // Non-burnable fuels (rock, water...) never absorb heat
                        if (!neighbour.Fuel.IsBurnable)
                            continue;

                        //Calculate WindFactor
                        var windFactor = WindCalculator.GetWindFactor(
                            cell.X,
                            cell.Y,
                            neighbour.X,
                            neighbour.Y,
                            simulation.Weather.WindDirectionDegrees,
                            simulation.Weather.WindSpeed);

                        //DEBUG:
                        if (windFactor > simulation.MaxWindFactorSeen)
                            simulation.MaxWindFactorSeen = windFactor;
                        else if (windFactor < simulation.MinWindFactorSeen)
                            simulation.MinWindFactorSeen = windFactor;

                        // Calculate SlopeFactor
                        var slopeFactor  = SlopeCalculator.GetSlopeFactor(cell.Height, neighbour.Height);
                        
                        // Calculate moisture factor, relative to the target fuel's moisture of extinction
                        var moistureFactor = MoistureCalculator.GetMoistureFactor(
                            neighbour.Moisture,
                            neighbour.Fuel.MoistureOfExtinction);

                        //Final heat transfer calculation: base heat comes from the burning (source) fuel
                        //TODO: Implement distance heat attenuation for diagonal cells based on distance.
                        //TODO: Link heat output to the source cell's own heat / remaining fuel.
                        float heatTransferred = cell.Fuel.HeatOutputPerTick
                                * windFactor
                                * slopeFactor
                                * moistureFactor;

                        // Cells at or above moisture of extinction receive nothing and stay Unburned
                        if (heatTransferred <= 0f)
                            continue;

                        heatUpdates.TryGetValue(neighbour, out var accumulated);
                        heatUpdates[neighbour] = accumulated + heatTransferred;


                        // TODO: Right now the same cell does not get heat fromt itself burning, and we should change that. We should also consider the heat from the cell itself burning to be higher than the heat from neighbors.
                        // 
                    }
                }
            }

            //Apply all heat updates to the cells as calculated before
            //TODO: If a cell is not heating, it can be cooling.
            // We therefore need a system for the rest of cells to cool down and show it if they are not heating.
            foreach (var update in heatUpdates)
            {
                update.Key.Heat += update.Value;

                if (update.Key.FireState == FireState.Unburned)
                {
                    update.Key.FireState =
                        FireState.Heating;
                }
            }
        }

        private void IgniteCells(Simulation simulation)
        {
            var map = simulation.Map;

            for (int x = 0; x < map.Width; x++)
            {
                for (int y = 0; y < map.Height; y++)
                {
                    var cell =
                        map.GetCell(x, y);

                    if (cell.FireState != FireState.Heating)
                        continue;

                    if (cell.Heat >= cell.Fuel.IgnitionThreshold)
                    {
                        cell.FireState =
                            FireState.Burning;
                    }
                }
            }
        }

        private void ConsumeFuel(Simulation simulation)
        {
            var map = simulation.Map;
            for (int x = 0; x < map.Width; x++)
            {
                for (int y = 0; y < map.Height; y++)
                {
                    var cell = map.GetCell(x, y);

                    if (cell.FireState != FireState.Burning)
                        continue;

                    //Consume fuel
                    cell.RemainingFuel -= cell.Fuel.FuelConsumptionPerTick;
                    if (cell.RemainingFuel <= 0)
                    {
                        cell.FireState = FireState.Burned;
                    }
                }
            }
        }
        #endregion
    }
}
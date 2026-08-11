using FireSim.Core.Enums;
using FireSim.Core.Models;


namespace FireSim.Core.Services
{

    public class FireEngine
    {
        #region Public Methods
        public void Ignite(Cell cell)
        {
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
                        if (!heatUpdates.ContainsKey(neighbour))
                            heatUpdates[neighbour] = 0;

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
                        
                        // Calculate moisture factor
                        // TODO: Change the moisture calculation method by modification of the ignition threshold
                        var moistureFactor =MoistureCalculator.GetMoistureFactor(neighbour.Moisture);
                        
                        //Final heat transfer calculation
                        //TODO: Implement distance heat attenuation fir diagonal cells based on distance.
                        

                        float heatTrasferred;
                        //if (cell.FireState == FireState.Burning)
                        //{
                            //cell.Heat += 10; // Cell heat increase 
                            // TODO: link to fuel consumed?
                            //heatTrasferred = cell.Heat * 0.2f; //Cell heat transfer to neighbors
                            //heatTrasferred = 10;
                            heatTrasferred = 6;

                        //}
                        //else // Burned cell
                        //{
                        //    cell.Heat -= 6; // Cell heat decrease
                        //    //heatTrasferred = cell.Heat * 0.05f; //Cell heat transfer to neighbors
                        //    heatTrasferred = 0f; //Cell heat transfer to neighbors
                        //}

                        heatUpdates[neighbour] += heatTrasferred
                                * windFactor
                                * slopeFactor
                                * moistureFactor;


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

                    if (cell.Heat >= 20) //NOTE: Threshold for ignition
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
                    cell.RemainingFuel -= 10; //NOTE: Fuel consumption rate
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
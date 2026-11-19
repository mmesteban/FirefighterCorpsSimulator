using FireSim.Core.Enums;
using FireSim.Core.Models;


namespace FireSim.Core.Services
{

    public class FireEngine
    {
        /// <summary>
        /// Fraction of its heat that every non-burning cell loses per tick (Newton-style cooling).
        /// </summary>
        public float CoolingRatePerTick { get; set; } = 0.1f;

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
            ApplyHeatTransfer(simulation); //Heat gain from burning neighbours plus cooling, applied at once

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


                    if (cell.FireState != FireState.Burning)
                        continue;

                    foreach (var neighbour in map.GetNeighbours(x, y))
                    {
                        // Non-burnable fuels (rock, water...) and burned-out cells never absorb heat
                        if (!neighbour.Fuel.IsBurnable || neighbour.FireState == FireState.Burned)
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

                        // Horizontal distance: cell size for orthogonal neighbours, cell size * sqrt(2) for diagonals
                        var distanceMeters = DistanceCalculator.GetDistanceMeters(
                            cell.X, cell.Y, neighbour.X, neighbour.Y, map.CellSizeMeters);
                        var distanceFactor = DistanceCalculator.GetDistanceFactor(distanceMeters, map.CellSizeMeters);

                        // Calculate SlopeFactor from the real terrain angle
                        var slopeFactor = SlopeCalculator.GetSlopeFactor(cell.Height, neighbour.Height, distanceMeters);

                        // Calculate moisture factor, relative to the target fuel's moisture of extinction
                        var moistureFactor = MoistureCalculator.GetMoistureFactor(
                            neighbour.Moisture,
                            neighbour.Fuel.MoistureOfExtinction);

                        //Final heat transfer calculation: base heat comes from the burning (source) fuel
                        //TODO: Link heat output to the source cell's own heat / remaining fuel.
                        float heatTransferred = cell.Fuel.HeatOutputPerTick
                                * distanceFactor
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

            ApplyHeatUpdates(map, heatUpdates);
        }

        /// <summary>
        /// Applies the accumulated heat gains and the per-tick cooling to every cell, all at once,
        /// and moves unburnt cells between Unburned, Heating and Cooling.
        /// </summary>
        private void ApplyHeatUpdates(GridMap map, Dictionary<Cell, float> heatUpdates)
        {
            for (int x = 0; x < map.Width; x++)
            {
                for (int y = 0; y < map.Height; y++)
                {
                    var cell = map.GetCell(x, y);
                    heatUpdates.TryGetValue(cell, out var received);

                    switch (cell.FireState)
                    {
                        case FireState.Burning:
                            // Fire front: keeps absorbing neighbour heat, no cooling while burning
                            cell.Heat += received;
                            break;

                        case FireState.Burned:
                            // Burned-out cells absorb nothing (excluded above) and their residual heat decays
                            cell.Heat = HeatLossCalculator.ApplyCooling(cell.Heat, CoolingRatePerTick);
                            break;

                        default: // Unburned, Heating, Cooling
                            cell.Heat = HeatLossCalculator.ApplyCooling(cell.Heat, CoolingRatePerTick) + received;

                            if (received > 0f)
                                cell.FireState = FireState.Heating;
                            else if (cell.Heat > 0f)
                                cell.FireState = FireState.Cooling;
                            else
                                cell.FireState = FireState.Unburned;
                            break;
                    }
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
// See https://aka.ms/new-console-template for more information

//Class to test the fire engine. 
//Key responsibilities:
//  1 Create scenario
//  2 Run simulation
//  3 Render ASCII map
//  4 Print statistics

using FireSim.ConsoleUI;
using FireSim.Core.Factories;
using FireSim.Core.Models;

// Setup: wind, ignition cell and terrain come from CLI args, or interactive prompts for anything missing.
// Run with --help for the list of flags.
var options = SimulationSetup.Resolve(args);
if (options is null)
    return;

var simulation = SimulationSetup.Build(options);
string setupSummary = SimulationSetup.Describe(options);

#region optional moisture overrides (not exposed in the setup yet)
//NOTE: SetUniformMoisture only sets a starting value; the weather then pulls fuels to equilibrium moisture.
//Test A: Uniform dry grass
//ScenarioFactory.SetUniformMoisture(simulation, 0.2f);
//Test B: Uniform wet grass
//ScenarioFactory.SetUniformMoisture(simulation, 0.6f);
//Test C: Wet ground barriers (horizontal and vertical), permanent: GroundMoisture keeps them wet
//ScenarioFactory.SetMoistureBarrier(simulation, 0.95f, 0, 79, 18, 19);
//ScenarioFactory.SetMoistureBarrier(simulation, 0.95f, 38, 39, 0, 39);
#endregion

#region optional fuel overrides (not exposed in the setup yet)
//Test D: Rock strip across the map (non-burnable firebreak)
//ScenarioFactory.SetFuelPatch(simulation, FuelCatalog.Rock, 0, 79, 10, 11);
//Test E: Vertical river
//ScenarioFactory.SetFuelPatch(simulation, FuelCatalog.Water, 60, 62, 0, 39);
//Test F: Pine forest block and shrub band
//ScenarioFactory.SetFuelPatch(simulation, FuelCatalog.PineForest, 45, 58, 22, 36);
//ScenarioFactory.SetFuelPatch(simulation, FuelCatalog.Shrub, 10, 30, 25, 32);
#endregion

// Declare the first burning cell
var (startX, startY) = SimulationSetup.GetStartCell(options.Start, simulation.Map);
simulation.FireEngine.Ignite(simulation.Map.GetCell(startX, startY));
// Start the rendering with overlay mode fire
OverlayMode currentOverlay = OverlayMode.Fire;
bool isPaused = false;

// Add after creating the simulation, before the loop
ConsoleRenderer.EnableAnsiSupport();
Console.CursorVisible = false;

while (true) 
{
    if (Console.KeyAvailable)
    {
        var key =
            Console.ReadKey(true);

        switch (key.Key)
        {
            case ConsoleKey.F:
                currentOverlay = OverlayMode.Fire;
                break;
            case ConsoleKey.H:
                currentOverlay = OverlayMode.Height;
                break;

            case ConsoleKey.M:
                currentOverlay = OverlayMode.Moisture;
                break;
            case ConsoleKey.V:
                currentOverlay = OverlayMode.Vegetation;
                break;
            case ConsoleKey.T:
                currentOverlay = OverlayMode.Heatmap;
                break;
            case ConsoleKey.C:
                // Cycle the view modes; Shift+C goes back (same keys as the web app).
                bool back = (key.Modifiers & ConsoleModifiers.Shift) != 0;
                currentOverlay = ConsoleRenderer.Cycle(currentOverlay, back ? -1 : 1);
                break;
            case ConsoleKey.Spacebar:
                if (isPaused)
                    isPaused = false;
                else
                    isPaused = true;
                break;
            case ConsoleKey.RightArrow:
                // Advance one tick when Right Arrow is pressed
                simulation.AdvanceTick();
                
                break;
        }
    }

    //Render the simulation
    ConsoleRenderer.Draw(simulation, currentOverlay, isPaused, setupSummary);
    // Only advance automatically if not paused
    if (!isPaused)
    {
        simulation.AdvanceTick();
    }
    Thread.Sleep(400);
}
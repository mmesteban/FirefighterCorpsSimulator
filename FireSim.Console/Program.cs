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

#region wind testing
//Test A: No wind
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40);
//Test B: Some wind
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40, 20, 90);
//Test C: Super wind
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40, 40, 90);
#endregion

#region testing for height
//Test A - Flat, no wind, 
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40);//Circle like 
//Test B - Slope, no wind.
//var simulation = ScenarioFactory.CreateSlopeScenario(80, 40);
//Test C - Slope, strong wind, wind direction aligned with slope. ???
//var simulation = ScenarioFactory.CreateSlopeScenario(80, 40, 40, 0);
//Test D - Slope, strong wind, wind direction against slope.
//var simulation = ScenarioFactory.CreateSlopeScenario(80, 40, 40, 180);
#endregion

#region testing for moisture
//Test A: Uniform dry grass
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40);
//ScenarioFactory.SetUniformMoisture(simulation, 0.2f);//Circle like 
//Test B: Uniform wet grass
//var simulation = ScenarioFactory.CreateFlatGrassland(80, 40);
//ScenarioFactory.SetUniformMoisture(simulation, 0.6f);//Circle like 
//Circle like 
//Test C: Wet barrier
var simulation = ScenarioFactory.CreateFlatGrassland(80, 40);
//ScenarioFactory.SetUniformMoisture(simulation, 0.2f);//Circle like 
//ScenarioFactory.SetMoistureBarrier(simulation, 0.95f, 0, 79, 18, 19);
//ScenarioFactory.SetMoistureBarrier(simulation, 0.95f, 38, 39, 0, 39);



#endregion




//Declare the centre
//var center = simulation.Map.GetCell(40, 20);
var center = simulation.Map.GetCell(0, 0);
//Declare the first burning cell
simulation.FireEngine.Ignite(center);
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
    ConsoleRenderer.Draw(simulation, currentOverlay, isPaused);
    // Only advance automatically if not paused
    if (!isPaused)
    {
        simulation.AdvanceTick();
    }
    Thread.Sleep(400);
}
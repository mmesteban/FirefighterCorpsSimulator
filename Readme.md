# Wildfire simulator

Readme under construction.

This project is a wildfire simulator that simulates the spread of wildfires based on various environmental factors such as wind, moisture, and terrain. The simulator is designed to help researchers and emergency responders better understand wildfire behavior and improve their response strategies.

## Running the console

```bash
dotnet run --project FireSim.Console                       # interactive: prompts for every option
dotnet run --project FireSim.Console -- --wind-dir 270 --wind-speed 20 --start tl --terrain moderate
dotnet run --project FireSim.Console -- --defaults         # no prompts; defaults for anything not given
dotnet run --project FireSim.Console -- --help
```

| Flag | Values | Default |
|---|---|---|
| `--wind-dir` | `0`–`359`, direction the wind comes **from**, clockwise from north (top of the screen). `270` = from the left, so the fire is pushed right. | `0` |
| `--wind-speed` | km/h, `>= 0`. Above ~37 km/h the upwind factor is already at its clamp. | `0` |
| `--start` | `center`, `tl`, `tr`, `bl`, `br` | `center` |
| `--terrain` | `flat`, `gentle` (rise 2/cell), `moderate` (5/cell), `steep` (10/cell). Slopes rise from left to right. | `flat` |

Any option that is missing or invalid is asked for interactively; Enter accepts the default. Internally the "from" angle is converted to the engine convention (`0°` = blowing toward +x, `90°` = toward +y / screen down) by `SimulationSetup.ToEngineDegrees`.

### Requires a real terminal

The console app is meant to be watched in a terminal window, and it only runs in one.

- **The setup phase works anywhere.** The prompts use `Console.ReadLine` and `Console.WriteLine`, which work just as well when input or output is piped or redirected, e.g. `printf '270\n20\n1\n3\n' | FireSim.Console.exe`.
- **The simulation phase needs an actual console window.** The render loop uses `Console.CursorVisible`, `Console.KeyAvailable` and `Console.ReadKey`. These need a real screen and keyboard. If stdout is redirected (for example piped into `head`), Windows throws `IOException: The handle is invalid` on `CursorVisible`. If stdin is redirected, `KeyAvailable` and `ReadKey` throw `InvalidOperationException`.

In practice: `dotnet run --project FireSim.Console` from a terminal, or F5 in VS Code or Visual Studio with a console attached, works normally. Running it from a script, from CI, or with piped input/output does not.

The fix, when it's needed, is a headless mode. For example, a `--ticks N` flag that skips the live renderer, runs N ticks and prints the final statistics. See *Notes for future development*.

### List of Implemented Features and Behaviours

## Fire Engine & Propagation

The simulator uses a **cellular automaton**: the map is a `GridMap` of `Cell` objects, and on every tick (`Simulation.AdvanceTick()`) the `FireEngine` runs a fixed pipeline over every cell in the grid. There is no event queue or per-cell scheduling — the whole grid is scanned once per phase, per tick.

### Cell state machine

Each `Cell` carries a `FireState`:

| State | Meaning |
|---|---|
| `Unburned` | Default state, not yet affected by nearby fire. |
| `Heating` | Received heat from a burning neighbour this tick but hasn't reached its ignition threshold yet. |
| `Burning` | On fire; actively radiating heat to neighbours and consuming its own fuel. |
| `Burned` | Fuel fully consumed; fire has gone out. Absorbs no more heat, and its residual heat decays. |
| `Cooling` | Unburnt cell that still holds heat but received none this tick. Goes back to `Heating` if heat arrives again, or to `Unburned` once its heat reaches 0. |

Transitions: `Unburned → Heating → Burning → Burned`, with the loop `Heating ⇄ Cooling → Unburned` for cells that warm up but never ignite. A cell is put into `Burning` directly (skipping `Heating`) only via `FireEngine.Ignite(cell)`, which is how a fire is first seeded (e.g. from a scenario factory) and sets `Heat = 100`. `Ignite` does nothing on a non-burnable cell.

### Fuel model

Every `Cell` has a `Fuel` (`FuelDefinition`) taken from the static `FuelCatalog`. The fuel sets how the cell burns and how the console draws it. Assigning `cell.Fuel` resets `FuelLoad` and `RemainingFuel` to the fuel's load, so assign fuels while building the map (for example with `ScenarioFactory.SetFuelPatch`).

| Id | Symbol | Fuel load | Burn / tick | Heat out | Ignition threshold | Moisture of extinction |
|---|---|---|---|---|---|---|
| `grass` | `,` | 100 | 10 | 6 | 20 | 0.8 |
| `shrub` | `%` | 200 | 10 | 8 | 30 | 0.7 |
| `pine_forest` | `T` | 400 | 10 | 10 | 40 | 0.6 |
| `rock` | `#` | 0 (non-burnable) | – | – | – | – |
| `water` | `w` | 0 (non-burnable) | – | – | – | – |

A fuel with `FuelLoad = 0` is non-burnable: it never receives heat and can't be ignited. You add a new type at runtime with `FuelCatalog.Register(new FuelDefinition { Id = ..., Symbol = ..., Color = ..., ... })`. Ids are case-insensitive and must be unique. Press `[V]` in the console to see the vegetation view, which draws each cell with its fuel's symbol and colour. Press `[T]` for the heat view: each cell shows a digit for its heat band (`0` = below 20, `1` = below 40, …, `9` = 180 or more), coloured with the heat gradient.

### The per-tick pipeline

`FireEngine.Step(simulation)` runs three phases in order, each phase doing a full grid pass:

1. **`ApplyHeatTransfer`** — every `Burning` cell pushes heat onto each of its 8 neighbours (Moore neighbourhood, via `GridMap.GetNeighbours`). Heat contributions from all burning neighbours of a given cell are accumulated in a `Dictionary<Cell, float>` first, then applied all at once at the end of the phase — this keeps the update order-independent within a tick (a cell doesn't see updates made earlier in the same pass). Non-burnable neighbours are skipped, and so are neighbours whose contribution is 0 because they are at or above moisture of extinction. Burned-out cells are skipped too. The deltas are then applied in one full-grid pass, together with **cooling**: every non-burning cell first loses `FireEngine.CoolingRatePerTick` (default `0.1`, i.e. 10 %) of its heat (`HeatLossCalculator.ApplyCooling`, snapped to 0 under `0.5`), then adds what it received. A cell that received heat becomes `Heating`. One that received none but still holds heat becomes `Cooling`, and one at 0 heat becomes `Unburned`. `Burning` cells don't cool and keep absorbing heat. `Burned` cells only cool. Because cooling also applies while a cell is being heated, a cell's heat levels off at `received / rate` instead of growing without limit, so partly wet cells can hold the fire.
2. **`IgniteCells`** — every `Heating` cell whose accumulated `Heat >= Fuel.IgnitionThreshold` is promoted to `Burning`.
3. **`ConsumeFuel`** — every `Burning` cell loses `RemainingFuel -= Fuel.FuelConsumptionPerTick` per tick; once `RemainingFuel <= 0` the cell becomes `Burned` and stops radiating heat (since only `Burning` cells are sources in step 1).

### Heat transfer formula

For each `(burning source, neighbour)` pair, the heat added to the neighbour is:

```
heat = source.Fuel.HeatOutputPerTick * windFactor * slopeFactor * moistureFactor
```

where the base heat comes from the burning (source) cell's fuel type. It does not yet depend on the source's current heat or remaining fuel. The three multipliers model the classic wildfire-spread drivers:

- **Wind (`WindCalculator.GetWindFactor`)** — projects the direction from source to neighbour onto the wind vector (built from `WindDirectionDegrees`). A neighbour directly downwind gets alignment `+1`, crosswind `0`, upwind `-1`. This is scaled by `windSpeed / 50` and added to a baseline of `1`, then clamped to `[0.25, 2.5]` — so fire spreads faster downwind and is suppressed (but never fully blocked) upwind.
- **Slope (`SlopeCalculator.GetSlopeFactor`)** — fire spreads faster uphill. Factor is `1 + (targetHeight - sourceHeight) * 0.05`, clamped to `[0.4, 1.5]`, so a neighbour higher than the source gets a boost and a lower neighbour gets dampened.
- **Moisture (`MoistureCalculator.GetMoistureFactor`)** — wetter fuel resists heating. Factor is `clamp(1 - neighbourMoisture / Mx, 0, 1)`, where `Mx` is the *target* cell's fuel `MoistureOfExtinction` (`Moisture` is a normalized `0`–`1` value, `0` = totally dry, `1` = saturated). At or above `Mx` the cell receives no heat at all, so a wet barrier (e.g. grass at moisture ≥ 0.8) stops the fire completely.

All three factors are multiplicative, so they compound (e.g. a downwind, uphill, dry neighbour heats up fastest).

### Grid & neighbourhood

`GridMap` stores cells in a 2D array and exposes `GetNeighbours(x, y)`, which yields the up-to-8 valid Moore-neighbourhood cells (diagonals included, out-of-bounds skipped). Heat transfer currently treats all 8 neighbours identically — diagonal neighbours are not attenuated for the extra distance (see Known limitations).

### Known limitations / simplifications (from in-code TODOs)

These are real gaps in the current model, not just style notes — worth knowing before trusting simulation output:

- A burning cell's current heat / remaining fuel doesn't influence how much heat it radiates. Only its fuel type does (`HeatOutputPerTick`).
- A cell doesn't gain extra heat from the fact that it's burning itself; only neighbour contributions are tracked.
- Diagonal neighbours (distance ≈1.41) are treated the same as orthogonal neighbours (distance 1) — no distance attenuation yet.
- Cooling is a single global rate. It doesn't depend on weather, fuel or moisture, and nothing (e.g. a firefighter) can actively cool a cell or restore its moisture yet.
- Moisture never changes during a run. Fire doesn't dry out the cells ahead of it.
- Cell size/resolution isn't modeled — one cell is an implicit fixed unit regardless of what area it represents, which affects how "fast" fire spreads relative to real-world scale.

## TODO list:

# Sprint 6
- [x] Test for moisture cases and subcases
	- [x] Create the test cases in factory.cs
- [x] Implement the colour preview for heat in each of the cells
- [ ] *OPTIONAL*: Implement debugging view mode ??? 
	- Not needed right now. 
	


# Sprint 7
- [ ] Implement testing structure in FireSim.Tests
- [ ] 

# Documentation & investigation
- [ ] Get my hands on a good wildfire sim paper using cellular automata and read it.


## Notes for future development

### Engine
- Cells need to keep gaining heat in a fire
- If a firefighter cools down an area, the cells should be able to decrease temp and also gain moisture. 
- Engine rework to make cells include information about their size. Make cell size a parameter of the simulation. 

### Console
- Headless / non-interactive mode (e.g. `--ticks N`, prints final stats, no live renderer). The console currently crashes when stdin or stdout is redirected (see *Requires a real terminal*). This isn't needed for visual use, but scripted runs, automated tests and the real-map integration will need it.
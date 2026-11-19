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
| `Heating` | Receiving heat from a burning neighbour but hasn't reached ignition threshold yet. |
| `Burning` | On fire; actively radiating heat to neighbours and consuming its own fuel. |
| `Burned` | Fuel fully consumed; fire has gone out. |
| `Cooling` | Reserved for future use — not yet driven by the engine (see Known limitations below). |

Transitions currently only move forward: `Unburned → Heating → Burning → Burned`. A cell is put into `Burning` directly (skipping `Heating`) only via `FireEngine.Ignite(cell)`, which is how a fire is first seeded (e.g. from a scenario factory) and sets `Heat = 100`.

### The per-tick pipeline

`FireEngine.Step(simulation)` runs three phases in order, each phase doing a full grid pass:

1. **`ApplyHeatTransfer`** — every `Burning` cell pushes heat onto each of its 8 neighbours (Moore neighbourhood, via `GridMap.GetNeighbours`). Heat contributions from all burning neighbours of a given cell are accumulated in a `Dictionary<Cell, float>` first, then applied all at once at the end of the phase — this keeps the update order-independent within a tick (a cell doesn't see updates made earlier in the same pass). Any cell that receives heat and is still `Unburned` flips to `Heating`.
2. **`IgniteCells`** — every `Heating` cell whose accumulated `Heat >= 20` (the ignition threshold) is promoted to `Burning`.
3. **`ConsumeFuel`** — every `Burning` cell loses `RemainingFuel -= 10` per tick; once `RemainingFuel <= 0` the cell becomes `Burned` and stops radiating heat (since only `Burning` cells are sources in step 1).

### Heat transfer formula

For each `(burning source, neighbour)` pair, the heat added to the neighbour is:

```
heat = BASE_HEAT * windFactor * slopeFactor * moistureFactor
```

where `BASE_HEAT` is currently a flat constant (`6`) rather than being derived from the source cell's own heat or fuel. The three multipliers model the classic wildfire-spread drivers:

- **Wind (`WindCalculator.GetWindFactor`)** — projects the direction from source to neighbour onto the wind vector (built from `WindDirectionDegrees`). A neighbour directly downwind gets alignment `+1`, crosswind `0`, upwind `-1`. This is scaled by `windSpeed / 50` and added to a baseline of `1`, then clamped to `[0.25, 2.5]` — so fire spreads faster downwind and is suppressed (but never fully blocked) upwind.
- **Slope (`SlopeCalculator.GetSlopeFactor`)** — fire spreads faster uphill. Factor is `1 + (targetHeight - sourceHeight) * 0.05`, clamped to `[0.4, 1.5]`, so a neighbour higher than the source gets a boost and a lower neighbour gets dampened.
- **Moisture (`MoistureCalculator.GetMoistureFactor`)** — wetter fuel resists heating. Factor is `1 - (neighbourMoisture * 0.9)`, using the *target* cell's own moisture (`Moisture` is a normalized `0`–`1` value, `0` = totally dry, `1` = saturated). This is intentionally left unclamped.

All three factors are multiplicative, so they compound (e.g. a downwind, uphill, dry neighbour heats up fastest).

### Grid & neighbourhood

`GridMap` stores cells in a 2D array and exposes `GetNeighbours(x, y)`, which yields the up-to-8 valid Moore-neighbourhood cells (diagonals included, out-of-bounds skipped). Heat transfer currently treats all 8 neighbours identically — diagonal neighbours are not attenuated for the extra distance (see Known limitations).

### Known limitations / simplifications (from in-code TODOs)

These are real gaps in the current model, not just style notes — worth knowing before trusting simulation output:

- A burning cell's own heat/fuel state doesn't influence how much heat it radiates — `BASE_HEAT` is a flat constant, not derived from `cell.Heat`.
- A cell doesn't gain extra heat from the fact that it's burning itself; only neighbour contributions are tracked.
- Diagonal neighbours (distance ≈1.41) are treated the same as orthogonal neighbours (distance 1) — no distance attenuation yet.
- There's no cooling/decay: non-heating cells never lose heat, and the `Cooling` state is defined but unused. A firefighter or burned-out area currently can't reduce a cell's heat or restore moisture.
- Ignition threshold (`20`) and fuel consumption rate (`10`/tick) are hardcoded in `FireEngine` rather than coming from `VegetationType`/fuel data — `FuelDefinition` exists as a model but isn't wired up yet, so all vegetation types currently behave identically.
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
- Cells should be able to decrease heat. Gain a "cooling down" state and behaviour compensating the "heating" one. 
	- This will need a rework of the enigine. If a firefighter cools down an area, the cells should be able to decrease temp and also gain moisture. 
- Engine rework to make cells include information about their size. Make cell size a parameter of the simulation. 

### Console
- Headless / non-interactive mode (e.g. `--ticks N`, prints final stats, no live renderer). The console currently crashes when stdin or stdout is redirected (see *Requires a real terminal*). This isn't needed for visual use, but scripted runs, automated tests and the real-map integration will need it.
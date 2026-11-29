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
| `--terrain` | `flat`, `gentle` (rise 2 m/cell), `moderate` (5 m/cell), `steep` (10 m/cell). Slopes rise from left to right. The prompt shows the resulting angle for the chosen cell size (e.g. 3.8° / 9.5° / 18.4° at 30 m). | `flat` |
| `--cell-size` | Cell side length in metres, `> 0`. Not prompted. | `30` |
| `--temp` | Air temperature in °C, `-30`–`60`. | `25` |
| `--humidity` | Relative humidity in %, `0`–`100`. Sets the fuel moisture through the equilibrium moisture content (see *Fuel moisture*). | `40` |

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

| Id | Symbol | Fuel load | Burn / tick | Heat out | Ignition threshold | Moisture of extinction | Time lag |
|---|---|---|---|---|---|---|---|
| `grass` | `,` | 100 | 10 | 6 | 20 | 0.8 | 1 h |
| `shrub` | `%` | 200 | 10 | 8 | 30 | 0.7 | 10 h |
| `pine_forest` | `T` | 400 | 10 | 10 | 40 | 0.6 | 100 h |
| `rock` | `#` | 0 (non-burnable) | – | – | – | – | – |
| `water` | `w` | 0 (non-burnable) | – | – | – | – | – |

A fuel with `FuelLoad = 0` is non-burnable: it never receives heat and can't be ignited. You add a new type at runtime with `FuelCatalog.Register(new FuelDefinition { Id = ..., Symbol = ..., Color = ..., ... })`. Ids are case-insensitive and must be unique. Press `[V]` in the console to see the vegetation view, which draws each cell with its fuel's symbol and colour. Press `[T]` for the heat view: each cell shows a digit for its heat band (`0` = below 20, `1` = below 40, …, `9` = 180 or more), coloured with the heat gradient.

### The per-tick pipeline

`FireEngine.Step(simulation)` runs four phases in order, each phase doing a full grid pass:

0. **`UpdateFuelMoisture`**: every unburnt, burnable cell's fuel moisture moves toward `max(EMC, GroundMoisture)` with its fuel's time lag (see *Fuel moisture*).
1. **`ApplyHeatTransfer`** — every `Burning` cell pushes heat onto each of its 8 neighbours (Moore neighbourhood, via `GridMap.GetNeighbours`). Heat contributions from all burning neighbours of a given cell are accumulated in a `Dictionary<Cell, float>` first, then applied all at once at the end of the phase — this keeps the update order-independent within a tick (a cell doesn't see updates made earlier in the same pass). Non-burnable neighbours are skipped, and so are neighbours whose contribution is 0 because they are at or above moisture of extinction. Burned-out cells are skipped too. The deltas are then applied in one full-grid pass, together with **cooling**: every non-burning cell first loses `FireEngine.CoolingRatePerTick` (default `0.1`, i.e. 10 %) of its heat (`HeatLossCalculator.ApplyCooling`, snapped to 0 under `0.5`), then adds what it received. A cell that received heat becomes `Heating`. One that received none but still holds heat becomes `Cooling`, and one at 0 heat becomes `Unburned`. `Burning` cells don't cool and keep absorbing heat. `Burned` cells only cool. Because cooling also applies while a cell is being heated, a cell's heat levels off at `received / rate` instead of growing without limit, so partly wet cells can hold the fire. In the same pass, **fire drying** removes `FireEngine.FireDryingPerHeatUnit × received` (default `0.002` per heat unit) from each unburnt cell's moisture, so sustained heat slowly dries out the fuel ahead of the fire.
2. **`IgniteCells`** — every `Heating` cell whose accumulated `Heat >= Fuel.IgnitionThreshold` is promoted to `Burning`.
3. **`ConsumeFuel`** — every `Burning` cell loses `RemainingFuel -= Fuel.FuelConsumptionPerTick` per tick; once `RemainingFuel <= 0` the cell becomes `Burned` and stops radiating heat (since only `Burning` cells are sources in step 1).

### Heat transfer formula

For each `(burning source, neighbour)` pair, the heat added to the neighbour is:

```
heat = source.Fuel.HeatOutputPerTick * distanceFactor * windFactor * slopeFactor * moistureFactor
```

where the base heat comes from the burning (source) cell's fuel type. It does not yet depend on the source's current heat or remaining fuel. The multipliers model distance and the classic wildfire-spread drivers:

- **Distance (`DistanceCalculator.GetDistanceFactor`)**: inverse-square falloff relative to an orthogonal neighbour, `1 / d²` with `d` in cells. Orthogonal neighbours get `1` and diagonal ones (`d = √2`) get `0.5`. In a no-wind test on flat ground this keeps the fire front round to within about 7 %, where the old equal weights produced a square. (`1 / d` gave a diamond about 10 % off.)

- **Wind (`WindCalculator.GetWindFactor`)** — projects the direction from source to neighbour onto the wind vector (built from `WindDirectionDegrees`). A neighbour directly downwind gets alignment `+1`, crosswind `0`, upwind `-1`. This is scaled by `windSpeed / 50` and added to a baseline of `1`, then clamped to `[0.25, 2.5]` — so fire spreads faster downwind and is suppressed (but never fully blocked) upwind.
- **Slope (`SlopeCalculator.GetSlopeFactor`)** — fire spreads faster uphill. The terrain angle is `θ = atan(Δh / horizontal distance)`, with distance = `CellSizeMeters` for orthogonal and `CellSizeMeters·√2` for diagonal neighbours. The factor is `exp(0.078·θ°)`, the slope term of the Alexandridis et al. (2008) cellular-automaton model, clamped to `[0.5, 3]`. Uphill boosts spread and downhill dampens it. The `0.5` floor (reached at about 9° downhill) keeps a backing fire creeping downslope instead of stopping, and the `3` cap (about 14° uphill) stops cliffs from blowing up the heat transfer.
- **Moisture (`MoistureCalculator.GetMoistureFactor`)** — wetter fuel resists heating. Factor is `clamp(1 - neighbourMoisture / Mx, 0, 1)`, where `Mx` is the *target* cell's fuel `MoistureOfExtinction` (`Moisture` is a normalized `0`–`1` value, `0` = totally dry, `1` = saturated). At or above `Mx` the cell receives no heat at all, and so isn't dried by the fire either.

All three factors are multiplicative, so they compound (e.g. a downwind, uphill, dry neighbour heats up fastest).

### Fuel moisture

`Cell.Moisture` is the **fuel moisture**, normalised as fuel moisture content (FMC) divided by the fibre saturation point of 35 %. So `0.214` = 7.5 % FMC, and `1` = saturated. It changes every tick:

- **Weather equilibrium.** `MoistureCalculator.GetEquilibriumMoistureContentPercent` computes the dead-fuel equilibrium moisture content (EMC) from `WeatherState.Temperature` (°C) and `Humidity` (% RH). It uses the Simard (1968) equations that the US NFDRS also uses. Some examples:

  | Weather | EMC | Normalised |
  |---|---|---|
  | 40 °C, 5 % RH | 1.1 % | 0.03 |
  | 35 °C, 15 % RH | 3.2 % | 0.09 |
  | 25 °C, 40 % RH (default) | 7.5 % | 0.21 |
  | 15 °C, 70 % RH | 13.1 % | 0.37 |
  | 10 °C, 95 % RH | 23.7 % | 0.68 (grass no longer spreads) |

- **Ground wetness.** `Cell.GroundMoisture` is a fixed soil / terrain wetness (river banks, marshes, wet valleys). The fuel drifts toward `max(EMC, GroundMoisture)`, so wet ground stays wet however dry the air is. `ScenarioFactory.SetMoistureBarrier` sets both values.
- **Time lag.** The fuel follows that target with `m += (target − m) · (1 − e^(−Δt/τ))`, where `Δt` = `Simulation.TickDurationSeconds` and `τ` = the fuel's `MoistureTimeLagHours`. These are the standard dead-fuel classes: grass 1 h, shrub 10 h, pine 100 h. After 2 h of drying weather, grass that started at `0.6` is down to `0.27`, shrub to `0.53` and pine to `0.59`.
- **Fire drying.** Received heat dries the fuel (see the pipeline). A wet-ground barrier at `0.6` therefore gives way under sustained fire, but one at `0.7` holds and recovers to its ground value afterwards.

`ScenarioFactory.ApplyEquilibriumMoisture` sets every cell's starting moisture to its target. The scenario factories call it, and so does the console after applying `--temp` / `--humidity`. `SetUniformMoisture` only sets a starting value, which then drifts toward the weather. The console shows the weather, the EMC, and the current min / max fuel moisture.

### Grid & neighbourhood

`GridMap` stores cells in a 2D array and exposes `GetNeighbours(x, y)`, which yields the up-to-8 valid Moore-neighbourhood cells (diagonals included, out-of-bounds skipped). Each cell is a square of side `GridMap.CellSizeMeters` (default `30` m, typical for DEM / Landsat rasters, set via the `GridMap` constructor or the factory `cellSizeMeters` parameter). Heights are in metres. One tick represents `Simulation.TickDurationSeconds` (default `60` s), and `Simulation.ElapsedTime` is shown in the console. The tick duration is nominal for now: the fuel and heat constants haven't been calibrated against real rates of spread. At the defaults, grass with no wind advances about one 30 m cell every 3.2 ticks.

## Real terrain (FireSim.Terrain)

`FireSim.Terrain` turns a map selection into a grid the engine can run: a centre point (lat/lon), a size in cells and a cell size in metres (`GridRequest`, max 1000 cells and 50 km per side).

```csharp
using var http = new HttpClient();
var builder = TerrainGridBuilder.CreateDefault(http, cacheDirectory: "terrain-cache");
TerrainGrid grid = await builder.BuildAsync(new GridRequest(new GeoPoint(40.75, -4.03), 200, 150, 30));
Simulation sim = grid.ToSimulation(new WeatherState(windSpeed: 15, windDirection: 90, temperature: 30, humidity: 20));
```

- **Geometry** (`GridGeometry`): cell `(0, 0)` is the north-west corner, x grows east and y grows south, the same as `GridMap.Cells[x, y]`. It uses a local projection on the WGS84 ellipsoid, so neighbouring cell centres are `CellSizeMeters` apart to within 0.1 %.
- **Height**: the Copernicus DEM GLO-30 (≈30 m), bilinearly interpolated at each cell centre. Missing tiles (open ocean) give 0 m.
- **Land cover**: ESA WorldCover 2021 (10 m). Each cell takes the most frequent class among n×n samples inside it. n adapts to the cell size (`ceil(cell / 10 m)`, clamped to 1–5): 1 sample for cells of 10 m or less, 3×3 for 30 m and 5×5 from 50 m. `LandCoverSamplesPerAxis` fixes n instead. Missing tiles count as water.
- **Cells finer than the data** (e.g. 5 m or 1 m) are supported: heights are interpolated smoothly between DEM pixels and land cover repeats each 10 m pixel, so no detail is invented. `TerrainGrid.Resolution` reports the cell size, the source resolutions, the sample count and the `CellsFinerThanElevation` / `CellsFinerThanLandCover` flags, so the UI can warn the user. Remember that the engine is still calibrated for 30 m cells (see *Notes for future development*).
- **Fuel mapping** (`LandCoverFuelMapper`): tree cover → pine forest; shrubland and mangroves → shrub; grassland, cropland and moss → grass; built-up, bare and unknown → rock; water, snow and wetland → water. The constructor takes overrides for when more fuel types exist.
- **Data access**: both datasets are public Cloud-Optimized GeoTIFFs on AWS Open Data and need no account or API key. `CloudGeoTiff` is a small built-in reader with no GDAL dependency. It downloads the header and only the 1024×1024 tiles the grid touches, through HTTP range requests. Tiles are kept in memory per source instance and, if a `cacheDirectory` is given, on disk.
- **Offline**: `TerrainGridBuilder.CreateSynthetic()` gives deterministic hills and a vegetation mosaic for tests and for frontend work without network access. Custom data plugs in through `IElevationSource` / `ILandCoverSource`.
- **Attribution required** wherever the data is shown: "Contains modified Copernicus DEM data (© DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018, provided under COPERNICUS by the European Union and ESA)" and "© ESA WorldCover project 2021 / Contains modified Copernicus Sentinel data (2021) processed by ESA WorldCover consortium" (CC-BY 4.0).
- **Limitations**: the DEM is a surface model, so heights include the tree canopy and buildings. Wetlands are treated as water until a wet-grass fuel (or `GroundMoisture`) is set from land cover. Grids that cross the ±180° meridian are not handled.

## Web API (FireSim.Api)

ASP.NET Core minimal API that serves terrain grids and runs simulations for the web frontend. Start it with `dotnet run --project FireSim.Api` (http://localhost:5020). [FireSim.Api.http](FireSim.Api/FireSim.Api.http) has ready-made requests.

| Method & path | Body | Returns |
|---|---|---|
| `GET /api/health` | | `{ status: "ok" }` |
| `GET /api/fuels` | | fuel types: id, name, `#rrggbb` colour, burnable, … |
| `POST /api/grids` | `{ latitude, longitude, width, height, cellSizeMeters, source: "Copernicus" \| "Synthetic" }` | `201` grid: id, bounds (corner lat/lons), resolution info, `fuelLegend` + `fuel` indices, `heights`, attribution |
| `GET /api/grids/{id}` | | the same grid |
| `POST /api/simulations` | `{ gridId, weather: { windFromDegrees, windSpeedKmh, temperatureCelsius, humidityPercent }, ignitions: [{x, y}] }` | `201` id, stats, full frame (`states`, `heat`) |
| `POST /api/simulations/{id}/step` | `{ ticks }` (1–100, default 1) | delta: changed cells since the last update |
| `POST /api/simulations/{id}/ignitions` | `{ cells: [{x, y}] }` | delta, plus `ignored` cells (non-burnable or already burned) |
| `GET /api/simulations/{id}` | | full frame, which also resets the delta baseline |
| `DELETE /api/grids/{id}`, `/api/simulations/{id}` | | `204` |

- **Frames** carry `states`, `heat` and `moisture` per cell (moisture normalised 0–1, FMC / 35 %). Deltas include a cell when its state, heat (±0.05) or moisture (±0.005) changed.
- **Wire conventions**: per-cell arrays are flat and row-major (`index = y * width + x`). `(0, 0)` is the north-west cell and y grows south. Wind is meteorological: the degrees it blows *from*, clockwise from north, converted by `WindCalculator.FromMeteorologicalDegrees`. `states` are `FireState` integers, and the names come in `fireStates`.
- **Deltas**: each step or ignition returns only the cells whose state or heat (±0.05) changed since the previous update, with `fromTick` / `tick`. A simulation's updates are meant for one client: if it misses one, it GETs the simulation to resync.
- **Storage**: grids and simulations live in memory and are dropped after 60 idle minutes or when more than 20 are stored (least recently used first). Restarting the server loses them. The settings are in the `FireSim` section of `appsettings.json`, together with the terrain disk cache folder (default: system temp) and the CORS origins (default: the Vite dev server, `http://localhost:5173`).
- **Errors**: `400` validation problem details, `404` unknown or expired id, `502` when terrain data can't be downloaded.
- **Payloads**: responses are Brotli/gzip compressed. A 200×150 grid is about 300 KB of JSON and about 100 KB over the wire.

## Web frontend (web/)

Vite + TypeScript + MapLibre GL single-page app. Run it next to the API:

```bash
dotnet run --project FireSim.Api        # terminal 1: http://localhost:5020
cd web && npm install && npm run dev    # terminal 2: open http://localhost:5173
```

The Vite dev server proxies `/api` to the API. Set `FIRESIM_API` to point the proxy somewhere else.

1. **Area**: click the map to set the centre, then choose the width, height and cell size. A dashed rectangle previews the area, and a note warns when cells are finer than the data. *Generate grid* downloads the terrain (or uses *Synthetic* offline).
2. **Weather**: wind direction is the direction the wind comes *from*. The arrow shows where it blows to.
3. **Fire**: with *Place fire* selected, click cells to add or remove ignition points, then *Start*. *Play* / *Pause* / *Step* advance the run, with *Ticks per update* and *Delay* controlling the speed. Clicking during a run lights new fires. *Reset* keeps the grid and discards the simulation.
4. **Keyboard** (the console app's keys, ignored while typing in a field): **V** (or **F**) Vegetation, **H** Elevation, **M** Moisture, **T** Heat, **C** / **Shift+C** cycle forward or back (Vegetation → Elevation → Moisture → Heat), **A** ASCII mode on/off, **Space** play/pause, **→** step.
5. **View**: **Vegetation** (the default: fuel colours plus fire states; the console's separate Fire and Vegetation overlays are one view here), **Elevation** (also with fire states), **Moisture** (fuel moisture once a simulation runs, dry tan to wet blue) and **Heat**. **ASCII mode** (checkbox or **A**) draws every view, on the Map and 3D tabs, the way the console does: one coloured character per cell on black. Vegetation shows the fuel symbol in its colour (`,` grass, `%` shrub, `T` pine forest, `#` rock, `w` water) until the fire reaches the cell, then `H` heating, `F` burning, `x` burned, `c` cooling in the heat colour; Elevation shows ` .·:-=+*#█` from low to high; Moisture and Heat show digits 0–9 (tenths of moisture, bands of 20 heat). Except for unburned vegetation, colours follow the console's heat gradient, so the fire shows on every layer; `*` marks an ignition point. Characters are sharp at any zoom, on any grid size: on the map they are drawn as text over the visible cells (a transparent canvas above the map that clicks pass through), and in 3D the graphics card draws them from a glyph atlas and a per-cell data texture, fading to the cells' average colour in the distance so nothing shimmers. When map cells are smaller than 8 px on screen, the map shows a pixel preview of the characters instead of text, which keeps zoomed-out views fast; zooming in past that switches to text. Also hillshade, overlay opacity, and a topographic or OpenStreetMap basemap. Hovering shows the cell, fuel, height, fire state and fuel moisture.
6. **3D tab**: the grid as a cut-out terrain block. The relief surface carries the current layer, and plain walls show the terrain profile on the four cut faces. **Contour lines** are draped on the surface, with the interval picked automatically from whole-metre steps (e.g. every 50 m, darker index lines every 5th); a checkbox toggles them. Index lines carry height labels in whole metres (e.g. "1250 m") that lie on the surface, read along the line with their top uphill, and break the line where they sit; if the relief is too small to contain an index line, every line is labelled. **Smoke** rises from burning cells, drifts downwind and fades; the *Smoke over fire fronts* checkbox (in the View section, shown on the 3D tab) turns it off. A **compass gizmo** in the bottom-left corner always shows north and turns with the camera; click it for a top view with north up. A **wind sock** stands on the north-west corner: it points downwind and lifts with wind speed (limp at 0, level from 30 km/h). It shows the Weather inputs before Start and the simulation's fixed weather after. Drag to orbit, right-drag or Shift-drag to pan, and use the wheel to zoom. Projection is axonometric (orthographic) by default, with a switch to perspective. There's a vertical exaggeration slider (1–5×) and camera presets (isometric NW/NE/SW/SE, top). Ignition clicks, the live fire animation and the hover info work the same as on the map; a drag never ignites.

The grid is drawn on a canvas with one pixel per cell, pinned to the grid's four corner coordinates through a MapLibre canvas source. The 3D view (three.js, loaded only when the 3D tab first opens) uses the same canvas as its surface texture, so every layer looks identical in both views. Its mesh has a vertex per cell corner, decimated to at most 512 segments per side on large grids, while the texture keeps per-cell detail. Updates apply the API's deltas to a client-side frame (`FireFrame`) and resync from a full snapshot if one is missed. The basemaps are community tile servers (OpenTopoMap, OpenStreetMap) with fair-use policies; a public deployment needs its own tile provider.

`npm test` runs the Vitest unit tests (geometry, frame and 3D mesh logic), and `npm run build` type-checks and bundles into `web/dist`.

### Known limitations / simplifications (from in-code TODOs)

These are real gaps in the current model, not just style notes — worth knowing before trusting simulation output:

- A burning cell's current heat / remaining fuel doesn't influence how much heat it radiates. Only its fuel type does (`HeatOutputPerTick`).
- A cell doesn't gain extra heat from the fact that it's burning itself; only neighbour contributions are tracked.
- Cooling is a single global rate. It doesn't depend on weather, fuel or moisture, and nothing (e.g. a firefighter) can actively cool a cell or restore its moisture yet.
- The weather is constant for the whole run (no day/night cycle, see *Notes for future development*). Only dead-fuel moisture is modelled: there's no live fuel moisture, curing, rain or dew.
- Cell size is used for geometry (slope angle, diagonal distance) but not for scale. Changing `CellSizeMeters` doesn't change how many ticks the fire needs to cross a cell, so spread in m/min scales with cell size. Calibrating rates of spread, i.e. making heat output and burn rates per second and per metre, is still to do.

## TODO list:

# Sprint 6
- [x] Test for moisture cases and subcases
	- [x] Create the test cases in factory.cs
- [x] Implement the colour preview for heat in each of the cells
- [ ] *OPTIONAL*: Implement debugging view mode ??? 
	- Not needed right now. 
	


# Sprint 7
- [x] Implement testing structure in FireSim.Tests (references Core and Terrain)
- [ ] Engine tests (heat transfer, moisture, slope/wind factors)

# Web app
- [x] Step 1: `ScenarioFactory.CreateFromGrid`, which builds a simulation from external height/fuel arrays
- [x] Step 2: `FireSim.Terrain`, which builds a terrain grid from Copernicus DEM and ESA WorldCover
- [x] Step 3: `FireSim.Api` (ASP.NET Core): grid generation, simulation sessions, delta updates
- [x] Step 4: `web/` frontend: map selection, grid overlay, fire animation
- [x] Move wind conversion into Core (`WindCalculator.FromMeteorologicalDegrees`)
- [x] 3D axonometric terrain-block viewport (Map | 3D tabs), with the console view modes (Fire, Vegetation, Elevation, Moisture, Heat)
- [x] QoL: 3D compass gizmo, wind sock, contour lines, plain walls; view-mode keyboard shortcuts (web and console, C / Shift+C cycle); 2D map locked top-down (no rotate or tilt)
- [x] 3D contour height labels, fire states on Elevation, Fire and Vegetation merged into one Vegetation view (web), 3D smoke over fire fronts
- [x] ASCII mode (web, Map and 3D): the console's characters per cell, toggled with A; sharp at any zoom (map text overlay, 3D shader)
- [ ] *Later*: push updates over SignalR instead of client-driven `step` calls, if polling becomes limiting
- [ ] *Later*: engine calibration for the cell size (see *Notes for future development*)

# Documentation & investigation
- [ ] Get my hands on a good wildfire sim paper using cellular automata and read it.


## Notes for future development

### Engine
- Cells need to keep gaining heat in a fire
- If a firefighter cools down an area, the cells should be able to decrease temp and also gain moisture. 
- Weather cycle: `WeatherState` is constant for the whole run. Add a time-varying weather model: a day/night cycle (temperature peaking mid-afternoon, relative humidity peaking before dawn, so fuels recover moisture overnight), wind changing over the day, and later real forecast or observation time series from a weather API. Fuel moisture already follows the weather through the equilibrium moisture content, so a changing `WeatherState` would feed straight into it.
- Recalibrate the model for the cell size the user picks. Cell size is already a simulation parameter (`GridMap.CellSizeMeters`), but only the geometry uses it (slope angle, diagonal distance). The fuel constants (`HeatOutputPerTick`, `FuelConsumptionPerTick`, `IgnitionThreshold`), `FireEngine.CoolingRatePerTick` and `Simulation.TickDurationSeconds` are tuned for the 30 m default. Right now the fire crosses one cell in about the same number of ticks whatever the cell size, so the spread speed in m/min just scales with cell size. Once a UI lets the user choose the cell size, those values have to be rescaled from it, for example by deriving the tick duration or the per-tick rates from a target rate of spread in m/min. That way a 10 m grid and a 100 m grid give the same real-world fire behaviour.

### Console
- Headless / non-interactive mode (e.g. `--ticks N`, prints final stats, no live renderer). The console currently crashes when stdin or stdout is redirected (see *Requires a real terminal*). This isn't needed for visual use, but scripted runs, automated tests and the real-map integration will need it.
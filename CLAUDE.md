# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Wildfire spread simulator (cellular automaton) in C# / .NET 8. `Readme.md` holds the authoritative description of the fire model (state machine, per-tick pipeline, heat-transfer formula, known limitations) plus the sprint TODO list. Keep it in sync when changing engine behaviour.

## Commands

```bash
dotnet build FirefighterCorpsSimulator.sln
dotnet run --project FireSim.Console          # interactive ASCII simulation
dotnet run --project FireSim.Api              # web API on http://localhost:5020 (see FireSim.Api/FireSim.Api.http)
cd web && npm install && npm run dev          # frontend on http://localhost:5173 (proxies /api to the API)
cd web && npm test                            # Vitest; `npm run build` = tsc type-check + Vite bundle
dotnet test FireSim.Tests                      # xUnit
dotnet test FireSim.Tests --filter "FullyQualifiedName~ClassName.MethodName"   # single test
```

There is no linter or formatter configured.

## Solution layout

- **FireSim.Core**: class library with all simulation logic. No UI dependencies.
- **FireSim.Console**: runnable harness that references Core. Renders the grid with 24-bit ANSI escape codes. `ConsoleRenderer.EnableAnsiSupport()` P/Invokes `kernel32` to enable VT processing on classic Windows consoles. Each frame is built into a single `StringBuilder` and written once (cursor-home plus clear-to-EOL, never `Console.Clear`) to avoid flicker. Keep that approach when changing the renderer.
- **FireSim.Terrain**: class library (references Core) that builds a `TerrainGrid` (heights, land cover, fuel ids) for a lat/lon, grid size and cell size, then `ToSimulation()` via `ScenarioFactory.CreateFromGrid`. `TerrainGridBuilder` takes an `IElevationSource` and an `ILandCoverSource`. The real ones are `CopernicusDemSource` and `EsaWorldCoverSource` (public COGs on AWS, read by the built-in `GeoTiff/CloudGeoTiff` range reader). `SyntheticTerrainSource` is the offline one. `GridGeometry` defines the cell ↔ lat/lon mapping: (0,0) = NW, y grows south. Land-cover classes map to fuels in `LandCoverFuelMapper`. Sources report their pixel size (`ElevationResolutionMeters` / `LandCoverResolutionMeters`). The builder picks land-cover samples per cell from it (`GetAdaptiveSamplesPerAxis`) and records everything in `TerrainGrid.Resolution`. Internals are visible to FireSim.Tests.
- **FireSim.Api**: ASP.NET Core minimal API (references Core and Terrain). Endpoints are in `Endpoints/`, wire records in `Contracts/Dtos.cs` (flat row-major arrays, meteorological wind) and mapping in `Contracts/DtoMapper.cs`. Grids (`StoredGrid`) and simulations (`SimulationSession`) live in singleton `ExpiringStore<T>`s (idle timeout + LRU cap). A `Simulation` is not thread-safe, so every access goes through `session.Gate`. `SimulationSession` keeps the last-sent states and heat so it can return deltas. `CaptureFrame()` resets that baseline. `TerrainService` creates a new `TerrainGridBuilder` per request, so tile memory isn't kept; repeat areas come from the disk cache. Settings live in the `FireSim` section of `ApiOptions` / appsettings. `Program` is `public partial` for `WebApplicationFactory`.
- **web/**: Vite + TypeScript + MapLibre GL frontend, no UI framework. `src/api.ts` is the typed client; keep it in sync with `FireSim.Api/Contracts/Dtos.cs`. `src/geo.ts` ports `GridGeometry` (preview rectangle) and does the click → cell mapping. `src/frame.ts` holds the client-side cell state and applies deltas. `src/render.ts` paints one canvas pixel per cell (fuel, elevation or heat layer, hillshade, fire states) for a MapLibre `canvas` source. After each redraw it calls `play(); pause();` to re-upload without animating. `src/main.ts` holds the UI state and wiring, including the Map | 3D tabs; map and 3D clicks share `handleCellClick`/`describeCell`. `src/view3d/terrainMesh.ts` builds the terrain-block geometry as pure typed arrays (vertices at cell corners, decimated to ≤ 512 segments per side, strata walls, base, outline) and has Vitest tests. `src/view3d/TerrainView.ts` owns the three.js scene: ortho and perspective cameras, OrbitControls, render on demand. It textures the top surface with the renderer's canvas (`CanvasTexture`, NearestFilter, `flipY = false`), so all layers come for free. three.js is lazy-loaded and pre-bundled in `vite.config.ts` `optimizeDeps`, because without that the first 3D switch reloads the page in dev. The 2D hillshade is not baked in while 3D is active, since the lighting already shades the relief. Layers (`BaseLayer`) follow the console `OverlayMode`s; fire states are drawn only on the Fire layer. Dependency versions are pinned exactly in `package.json`.
- **FireSim.Tests**: xUnit project referencing Core, Terrain and Api. Tests are under `Core/`, `Terrain/` and `Api/`. The API tests run the real HTTP pipeline with synthetic terrain. Network-free: `Terrain/TestTiff.cs` writes in-memory GeoTIFFs and serves them through a fake range-request `HttpMessageHandler`.

## Architecture

- `Simulation` owns a `GridMap`, a `WeatherState` and a `FireEngine`. `AdvanceTick()` increments `CurrentTick` and calls `FireEngine.Step(this)`.
- `FireEngine.Step` runs four full-grid passes in order: `UpdateFuelMoisture` → `ApplyHeatTransfer` → `IgniteCells` → `ConsumeFuel`. Heat transfer accumulates per-neighbour deltas in a dictionary and applies them at the end of the pass, so updates within a tick are order-independent. `ApplyHeatUpdates` then applies the deltas together with cooling (`HeatLossCalculator.ApplyCooling`, `FireEngine.CoolingRatePerTick` default 0.1) in one grid pass, and sets the Unburned/Heating/Cooling state. Fire drying (`FireDryingPerHeatUnit`, default 0.002 × heat received) is applied in the same pass. Preserve this double-buffered behaviour.
- Per-neighbour heat = `source.Fuel.HeatOutputPerTick * distance * wind * slope * moisture`. Each factor comes from a static calculator in `FireSim.Core/Services/` (`DistanceCalculator`: `1/d²`, diagonal 0.5; `WindCalculator`; `SlopeCalculator`: `exp(0.078·θ°)` with `θ = atan(Δh / distanceMeters)`, clamped `[0.5, 3]`; `MoistureCalculator`). New spread drivers should follow the same pattern: a pure static factor function, multiplied in `ApplyHeatTransfer`. The moisture factor is `clamp(1 - m / Fuel.MoistureOfExtinction, 0, 1)`. Neighbours that are non-burnable, already `Burned`, or receive 0 heat are skipped.
- Fuel model: each `Cell.Fuel` is a `FuelDefinition` record from the static `FuelCatalog` (`FireSim.Core/Models/FuelCatalog.cs`), keyed by a case-insensitive string id. Built-ins are `Grass`, `Shrub`, `PineForest`, `Rock` and `Water`, and new ones are added with `FuelCatalog.Register`. A definition holds the ignition threshold, fuel load, burn rate, heat output, moisture of extinction, plus the console `Symbol` and `Color` (`DisplayColor`). `FuelLoad == 0` means non-burnable. Setting `Cell.Fuel` resets `FuelLoad`/`RemainingFuel`. The engine has no tuning constants left except `Ignite()` setting heat `100`.
- `ScenarioFactory` builds `Simulation` instances (`CreateFlatGrassland`, `CreateSlopeScenario`, `CreateFromGrid` for external `[x, y]` height/fuel-id arrays) and has helpers to mutate moisture (`SetUniformMoisture`, `SetMoistureBarrier`) and fuel (`SetFuelPatch`).
- `Simulation.MaxWindFactorSeen` / `MinWindFactorSeen` are debug fields written by the engine and shown by the renderer.

## Conventions and gotchas

- The scenario is chosen at startup by `FireSim.Console/SimulationSetup.cs`: CLI flags (`--wind-dir`, `--wind-speed`, `--start`, `--terrain`, `--cell-size`, `--temp`, `--humidity`, `--defaults`, `--help`; `--cell-size` is flag-only, not prompted), with interactive prompts for anything missing or invalid. User wind direction is meteorological "from" (0° = from north/top, clockwise) and is converted with `WindCalculator.FromMeteorologicalDegrees` (`from + 90`), which the console's `ToEngineDegrees` and the API both use. Moisture overrides are still commented-out lines in `Program.cs`.
- Grid indexing is `Cells[x, y]` (width first). The renderer's internal buffer is `[y, x]`.
- `GridMap.MinHeight`, `MaxHeight` and `Heightpercentiles` are cached. Call `GridMap.RecomputeHeightStats()` after assigning heights (the scenario factories do), or the height overlay is stale.
- `GridMap` lives in namespace `FireSim.Core` even though the file is under `Models/`. Other models use `FireSim.Core.Models`. The console project's namespace is `FireSim.ConsoleUI`.
- `GridMap.CellSizeMeters` (default 30) is the cell side length and heights are in metres. `Simulation.TickDurationSeconds` (default 60) is nominal, not calibrated.
- `Cell.Moisture` is fuel moisture, normalised 0–1 as FMC / 35 % (fibre saturation). Each tick it drifts toward `max(EMC, Cell.GroundMoisture)` with the fuel's `MoistureTimeLagHours`. EMC comes from `WeatherState.Temperature` (°C) and `Humidity` (%) through Simard's equations in `MoistureCalculator`. `GroundMoisture` is static terrain wetness, set by `SetMoistureBarrier`. Call `ScenarioFactory.ApplyEquilibriumMoisture` after changing the weather before the run. Wind direction is in degrees, with 0° pointing toward +x. `WindSpeed` is in km/h.
- Development happens on `main_dev`. PRs target `main`.

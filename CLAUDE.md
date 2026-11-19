# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Wildfire spread simulator (cellular automaton) in C# / .NET 8. `Readme.md` holds the authoritative description of the fire model (state machine, per-tick pipeline, heat-transfer formula, known limitations) plus the sprint TODO list. Keep it in sync when changing engine behaviour.

## Commands

```bash
dotnet build FirefighterCorpsSimulator.sln
dotnet run --project FireSim.Console          # interactive ASCII simulation
dotnet test FireSim.Tests                      # xUnit
dotnet test FireSim.Tests --filter "FullyQualifiedName~ClassName.MethodName"   # single test
```

There is no linter or formatter configured.

## Solution layout

- **FireSim.Core**: class library with all simulation logic. No UI dependencies.
- **FireSim.Console**: runnable harness that references Core. Renders the grid with 24-bit ANSI escape codes. `ConsoleRenderer.EnableAnsiSupport()` P/Invokes `kernel32` to enable VT processing on classic Windows consoles. Each frame is built into a single `StringBuilder` and written once (cursor-home plus clear-to-EOL, never `Console.Clear`) to avoid flicker. Keep that approach when changing the renderer.
- **FireSim.Tests**: xUnit project. Currently only a placeholder test, and it **does not yet reference FireSim.Core**. Add a `ProjectReference` before writing real tests (Sprint 7 in the README).

## Architecture

- `Simulation` owns a `GridMap`, a `WeatherState` and a `FireEngine`. `AdvanceTick()` increments `CurrentTick` and calls `FireEngine.Step(this)`.
- `FireEngine.Step` runs three full-grid passes in order: `ApplyHeatTransfer` → `IgniteCells` → `ConsumeFuel`. Heat transfer accumulates per-neighbour deltas in a dictionary and applies them at the end of the pass, so updates within a tick are order-independent. Preserve this double-buffered behaviour.
- Per-neighbour heat = `6 * wind * slope * moisture`. Each factor comes from a static calculator in `FireSim.Core/Services/` (`WindCalculator`, `SlopeCalculator`, `MoistureCalculator`). New spread drivers should follow the same pattern: a pure static factor function, multiplied in `ApplyHeatTransfer`.
- Tuning constants are hardcoded in `FireEngine`: ignition threshold `20`, fuel burn `10`/tick, `Ignite()` sets heat `100`. `FuelDefinition` and `VegetationType` exist but are not wired in, so all vegetation currently behaves the same. `FireState.Cooling` is defined but unused.
- `ScenarioFactory` builds `Simulation` instances (`CreateFlatGrassland`, `CreateSlopeScenario`) and has helpers to mutate moisture (`SetUniformMoisture`, `SetMoistureBarrier`).
- `Simulation.MaxWindFactorSeen` / `MinWindFactorSeen` are debug fields written by the engine and shown by the renderer.

## Conventions and gotchas

- To choose which scenario runs, comment code in or out in `FireSim.Console/Program.cs`. It is organised in `#region` blocks per feature under test (wind, height, moisture), plus the ignition cell. There is no CLI argument parsing.
- Grid indexing is `Cells[x, y]` (width first). The renderer's internal buffer is `[y, x]`.
- `GridMap` computes `MinHeight`, `MaxHeight` and `Heightpercentiles` once, in its constructor, before scenario factories assign heights. The height overlay therefore uses stale values unless that is recomputed.
- `GridMap` lives in namespace `FireSim.Core` even though the file is under `Models/`. Other models use `FireSim.Core.Models`. The console project's namespace is `FireSim.ConsoleUI`.
- `Moisture` is normalised to 0–1. Wind direction is in degrees, with 0° pointing toward +x. `WindSpeed` is in km/h.
- Development happens on `main_dev`. PRs target `main`.

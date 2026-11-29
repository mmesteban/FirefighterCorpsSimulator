using FireSim.Core.Enums;

namespace FireSim.Api.Contracts
{
    // Wire format conventions:
    // - Per-cell arrays are flat and row-major: index = y * width + x.
    // - Cell (0, 0) is the north-west corner; x grows east, y grows south (same as GridMap.Cells[x, y]).
    // - Wind direction is meteorological: degrees the wind blows FROM, clockwise from north.

    public enum TerrainSource
    {
        /// <summary>Copernicus DEM GLO-30 heights + ESA WorldCover land cover (internet access needed).</summary>
        Copernicus,
        /// <summary>Offline deterministic hills and vegetation, for development.</summary>
        Synthetic,
    }

    public sealed record GeoPointDto(double Latitude, double Longitude);

    public sealed record CellRef(int X, int Y);

    // ---- Grids ----

    public sealed record CreateGridRequest(
        double Latitude,
        double Longitude,
        int Width,
        int Height,
        float CellSizeMeters,
        TerrainSource Source = TerrainSource.Copernicus);

    public sealed record GridBoundsDto(GeoPointDto Center, GeoPointDto NorthWest, GeoPointDto NorthEast, GeoPointDto SouthEast, GeoPointDto SouthWest);

    public sealed record ResolutionDto(
        double CellSizeMeters,
        double ElevationMeters,
        double LandCoverMeters,
        int LandCoverSamplesPerAxis,
        bool CellsFinerThanElevation,
        bool CellsFinerThanLandCover);

    public sealed record GridResponse(
        string Id,
        TerrainSource Source,
        int Width,
        int Height,
        float CellSizeMeters,
        GridBoundsDto Bounds,
        ResolutionDto Resolution,
        float MinHeight,
        float MaxHeight,
        /// <summary>Fuel ids used by this grid; <see cref="Fuel"/> holds indices into it.</summary>
        string[] FuelLegend,
        int[] Fuel,
        float[] Heights,
        string[] Attribution);

    public sealed record FuelDto(
        string Id,
        string DisplayName,
        string Color,
        /// <summary>Single character the console app draws for this fuel (used by the web's ASCII mode).</summary>
        string Symbol,
        bool Burnable,
        float FuelLoad,
        /// <summary>Null for fuels that never ignite.</summary>
        float? IgnitionThreshold,
        float MoistureOfExtinction);

    // ---- Simulations ----

    public sealed record WeatherDto(
        float WindFromDegrees = 0,
        float WindSpeedKmh = 0,
        float TemperatureCelsius = 25,
        float HumidityPercent = 40);

    public sealed record CreateSimulationRequest(string GridId, WeatherDto? Weather = null, CellRef[]? Ignitions = null);

    public sealed record IgniteRequest(CellRef[] Cells);

    public sealed record StepRequest(int Ticks = 1);

    public sealed record SimulationStatsDto(
        int Unburned,
        int Heating,
        int Burning,
        int Cooling,
        int Burned,
        double BurnedAreaHectares);

    /// <summary>
    /// Full state of every cell. <see cref="States"/> holds <see cref="FireState"/> values as integers;
    /// <see cref="Moisture"/> is fuel moisture normalised 0–1 (FMC / 35 %, see Cell.Moisture).
    /// </summary>
    public sealed record FrameDto(int[] States, float[] Heat, float[] Moisture);

    public sealed record SimulationResponse(
        string Id,
        string GridId,
        int Width,
        int Height,
        float CellSizeMeters,
        long Tick,
        double ElapsedSeconds,
        WeatherDto Weather,
        SimulationStatsDto Stats,
        string[] FireStates,
        FrameDto Frame);

    /// <summary>
    /// Cells whose state, heat or moisture changed since the previous update sent for this simulation
    /// (<see cref="FromTick"/>). Parallel arrays: Indices[i] (row-major) has state States[i], heat Heat[i]
    /// and moisture Moisture[i].
    /// If a client misses an update, GET the simulation to resynchronise from a full frame.
    /// </summary>
    public sealed record FrameDeltaResponse(
        string SimulationId,
        long FromTick,
        long Tick,
        double ElapsedSeconds,
        SimulationStatsDto Stats,
        bool FireActive,
        int[] Indices,
        int[] States,
        float[] Heat,
        float[] Moisture,
        CellRef[]? Ignored = null);
}

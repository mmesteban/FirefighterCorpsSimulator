using System.Globalization;
using System.Text;
using FireSim.Core;
using FireSim.Core.Factories;
using FireSim.Core.Models;
using FireSim.Core.Services;

namespace FireSim.ConsoleUI
{
    public enum StartPosition
    {
        Center,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    public enum TerrainPreset
    {
        Flat,
        GentleSlope,
        ModerateSlope,
        SteepSlope
    }

    /// <summary>
    /// User-facing simulation options.
    /// WindFromDegrees uses the meteorological convention: the direction the wind comes FROM,
    /// clockwise from north (top of the screen). Use <see cref="SimulationSetup.ToEngineDegrees"/>
    /// to convert to the engine's convention.
    /// </summary>
    public record SimulationOptions(int WindFromDegrees, float WindSpeedKmh, StartPosition Start, TerrainPreset Terrain,
        float CellSizeMeters = GridMap.DefaultCellSizeMeters, float TemperatureCelsius = 25f, float HumidityPercent = 40f);

    /// <summary>
    /// Builds a simulation from command-line arguments, prompting interactively for anything missing or invalid.
    /// </summary>
    public static class SimulationSetup
    {
        private const int DefaultWindFrom = 0;
        private const float DefaultWindSpeed = 0f;
        private const StartPosition DefaultStart = StartPosition.Center;
        private const TerrainPreset DefaultTerrain = TerrainPreset.Flat;
        private const float DefaultTemperature = 25f;
        private const float DefaultHumidity = 40f;

        private static readonly (string Arg, StartPosition Value, string Label)[] StartOptions =
        {
            ("center", StartPosition.Center, "Center"),
            ("tl", StartPosition.TopLeft, "Top-left"),
            ("tr", StartPosition.TopRight, "Top-right"),
            ("bl", StartPosition.BottomLeft, "Bottom-left"),
            ("br", StartPosition.BottomRight, "Bottom-right"),
        };

        private static readonly (string Arg, TerrainPreset Value, string Label, float RisePerCell)[] TerrainOptions =
        {
            ("flat", TerrainPreset.Flat, "Flat", 0f),
            ("gentle", TerrainPreset.GentleSlope, "Gentle slope", 2f),
            ("moderate", TerrainPreset.ModerateSlope, "Moderate slope", 5f),
            ("steep", TerrainPreset.SteepSlope, "Steep slope", 10f),
        };

        private static readonly string[] CompassPoints =
        {
            "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
            "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"
        };

        #region Public API

        /// <summary>
        /// Resolves the options from args, prompting for anything missing or invalid.
        /// Returns null when the program should exit (e.g. --help).
        /// </summary>
        public static SimulationOptions? Resolve(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            int? windFrom = null;
            float? windSpeed = null;
            float? temperature = null;
            float? humidity = null;
            StartPosition? start = null;
            TerrainPreset? terrain = null;
            float cellSize = GridMap.DefaultCellSizeMeters;
            bool useDefaults = false;

            for (int i = 0; i < args.Length; i++)
            {
                string flag = args[i].ToLowerInvariant();

                if (flag is "--help" or "-h" or "/?")
                {
                    PrintHelp();
                    return null;
                }
                if (flag == "--defaults")
                {
                    useDefaults = true;
                    continue;
                }

                if (flag is not ("--wind-dir" or "--wind-speed" or "--start" or "--terrain" or "--cell-size" or "--temp" or "--humidity"))
                {
                    Warn($"Ignoring unknown argument '{args[i]}' (see --help)");
                    continue;
                }

                if (i + 1 >= args.Length)
                {
                    Warn($"Ignoring {flag}: missing value");
                    continue;
                }

                string value = args[++i];
                switch (flag)
                {
                    case "--wind-dir":
                        windFrom = TryParseWindDir(value);
                        if (windFrom is null) Warn($"Ignoring --wind-dir '{value}' (expected a whole number 0-359)");
                        break;
                    case "--wind-speed":
                        windSpeed = TryParseWindSpeed(value);
                        if (windSpeed is null) Warn($"Ignoring --wind-speed '{value}' (expected a number >= 0)");
                        break;
                    case "--start":
                        start = TryParseStart(value);
                        if (start is null) Warn($"Ignoring --start '{value}' (expected {string.Join("|", StartOptions.Select(o => o.Arg))})");
                        break;
                    case "--terrain":
                        terrain = TryParseTerrain(value);
                        if (terrain is null) Warn($"Ignoring --terrain '{value}' (expected {string.Join("|", TerrainOptions.Select(o => o.Arg))})");
                        break;
                    case "--temp":
                        temperature = TryParseTemperature(value);
                        if (temperature is null) Warn($"Ignoring --temp '{value}' (expected °C between -30 and 60)");
                        break;
                    case "--humidity":
                        humidity = TryParseHumidity(value);
                        if (humidity is null) Warn($"Ignoring --humidity '{value}' (expected % between 0 and 100)");
                        break;
                    case "--cell-size":
                        var parsedCellSize = TryParseCellSize(value);
                        if (parsedCellSize is null) Warn($"Ignoring --cell-size '{value}' (expected a number of metres > 0)");
                        else cellSize = parsedCellSize.Value;
                        break;
                }
            }

            if (useDefaults)
            {
                return new SimulationOptions(
                    windFrom ?? DefaultWindFrom,
                    windSpeed ?? DefaultWindSpeed,
                    start ?? DefaultStart,
                    terrain ?? DefaultTerrain,
                    cellSize,
                    temperature ?? DefaultTemperature,
                    humidity ?? DefaultHumidity);
            }

            bool prompted = windFrom is null || windSpeed is null || temperature is null || humidity is null || start is null || terrain is null;
            if (prompted)
            {
                Console.WriteLine();
                Console.WriteLine("=== FireSim setup ===  (Enter = default, see --help for flags)");
                Console.WriteLine();
            }

            int resolvedWindFrom = windFrom ?? PromptWindDir();
            if (windFrom is not null) Console.WriteLine($"Wind direction: {resolvedWindFrom}° (from args)");

            float resolvedWindSpeed = windSpeed ?? PromptWindSpeed();
            if (windSpeed is not null) Console.WriteLine($"Wind speed: {resolvedWindSpeed.ToString(CultureInfo.InvariantCulture)} km/h (from args)");

            float resolvedTemperature = temperature ?? PromptTemperature();
            if (temperature is not null) Console.WriteLine($"Temperature: {resolvedTemperature.ToString(CultureInfo.InvariantCulture)} °C (from args)");

            float resolvedHumidity = humidity ?? PromptHumidity();
            if (humidity is not null) Console.WriteLine($"Humidity: {resolvedHumidity.ToString(CultureInfo.InvariantCulture)} % (from args)");

            StartPosition resolvedStart = start ?? PromptStart();
            if (start is not null) Console.WriteLine($"Fire start: {StartLabel(resolvedStart)} (from args)");

            TerrainPreset resolvedTerrain = terrain ?? PromptTerrain(cellSize);
            if (terrain is not null) Console.WriteLine($"Terrain: {TerrainLabel(resolvedTerrain)} (from args)");

            if (cellSize != GridMap.DefaultCellSizeMeters) Console.WriteLine($"Cell size: {cellSize.ToString(CultureInfo.InvariantCulture)} m (from args)");

            var options = new SimulationOptions(resolvedWindFrom, resolvedWindSpeed, resolvedStart, resolvedTerrain, cellSize,
                resolvedTemperature, resolvedHumidity);

            if (prompted)
            {
                Console.WriteLine();
                Console.WriteLine($"Starting: {Describe(options)}");
                if (!Console.IsInputRedirected)
                {
                    Console.WriteLine("Press any key to begin...");
                    Console.ReadKey(true);
                    Console.Clear();
                }
            }

            return options;
        }

        /// <summary>
        /// Converts a meteorological "from" direction (clockwise from north, north = top of screen)
        /// to the engine's convention (0° = blowing toward +x, 90° = blowing toward +y / screen down).
        /// See <see cref="WindCalculator.FromMeteorologicalDegrees"/>.
        /// </summary>
        public static int ToEngineDegrees(int windFromDegrees) => (int)WindCalculator.FromMeteorologicalDegrees(windFromDegrees);

        public static Simulation Build(SimulationOptions options, int width = 80, int height = 40)
        {
            float engineDegrees = ToEngineDegrees(options.WindFromDegrees);

            Simulation simulation;
            if (options.Terrain == TerrainPreset.Flat)
            {
                simulation = ScenarioFactory.CreateFlatGrassland(width, height, options.WindSpeedKmh, engineDegrees, options.CellSizeMeters);
            }
            else
            {
                float risePerCell = TerrainOptions.First(o => o.Value == options.Terrain).RisePerCell;
                simulation = ScenarioFactory.CreateSlopeScenario(width, height, options.WindSpeedKmh, engineDegrees, risePerCell, options.CellSizeMeters);
            }

            // Weather drives fuel moisture: start every cell at the equilibrium moisture for this weather
            simulation.Weather.Temperature = options.TemperatureCelsius;
            simulation.Weather.Humidity = options.HumidityPercent;
            ScenarioFactory.ApplyEquilibriumMoisture(simulation);
            return simulation;
        }

        public static (int X, int Y) GetStartCell(StartPosition position, GridMap map) => position switch
        {
            StartPosition.TopLeft => (0, 0),
            StartPosition.TopRight => (map.Width - 1, 0),
            StartPosition.BottomLeft => (0, map.Height - 1),
            StartPosition.BottomRight => (map.Width - 1, map.Height - 1),
            _ => (map.Width / 2, map.Height / 2),
        };

        public static string Describe(SimulationOptions options)
        {
            string speed = options.WindSpeedKmh.ToString(CultureInfo.InvariantCulture);
            return $"Wind from {options.WindFromDegrees}° ({CompassLabel(options.WindFromDegrees)}) @ {speed} km/h" +
                   $" | Start: {StartLabel(options.Start)}" +
                   $" | {options.TemperatureCelsius.ToString(CultureInfo.InvariantCulture)} °C, {options.HumidityPercent.ToString(CultureInfo.InvariantCulture)} % RH" +
                   $" (fuel moisture {MoistureCalculator.GetEquilibriumMoistureContentPercent(options.TemperatureCelsius, options.HumidityPercent).ToString("F1", CultureInfo.InvariantCulture)} %)" +
                   $" | Terrain: {TerrainLabel(options.Terrain)}" +
                   $" | Cell: {options.CellSizeMeters.ToString(CultureInfo.InvariantCulture)} m";
        }

        #endregion

        #region Prompts

        private static int PromptWindDir()
        {
            Console.WriteLine("Wind direction - where the wind comes FROM, degrees clockwise from north");
            Console.WriteLine("  0 = from top (N), 90 = from right (E), 180 = from bottom (S), 270 = from left (W)");
            return Prompt($"  [0-359, default {DefaultWindFrom}]: ", DefaultWindFrom, TryParseWindDir,
                "Must be a whole number between 0 and 359.");
        }

        private static float PromptWindSpeed()
        {
            Console.WriteLine("Wind speed in km/h  (above ~37 km/h the upwind effect is already at its limit)");
            return Prompt($"  [>= 0, default {DefaultWindSpeed}]: ", DefaultWindSpeed, TryParseWindSpeed,
                "Must be a number greater than or equal to 0.");
        }

        private static float PromptTemperature()
        {
            Console.WriteLine("Air temperature in °C");
            return Prompt($"  [-30 to 60, default {DefaultTemperature}]: ", DefaultTemperature, TryParseTemperature,
                "Must be a number between -30 and 60.");
        }

        private static float PromptHumidity()
        {
            Console.WriteLine("Relative humidity in %  (drives fuel moisture: 15 = very dry, 40 = typical, 90+ = fog, fire barely spreads)");
            return Prompt($"  [0-100, default {DefaultHumidity}]: ", DefaultHumidity, TryParseHumidity,
                "Must be a number between 0 and 100.");
        }

        private static StartPosition PromptStart()
        {
            Console.WriteLine("Fire start position");
            Console.WriteLine("  " + string.Join("  ", StartOptions.Select((o, i) => $"{i + 1}) {o.Label}")));
            int defaultIndex = Array.FindIndex(StartOptions, o => o.Value == DefaultStart) + 1;
            int choice = Prompt($"  [1-{StartOptions.Length}, default {defaultIndex}]: ", defaultIndex,
                s => TryParseMenu(s, StartOptions.Length),
                $"Must be a number between 1 and {StartOptions.Length}.");
            return StartOptions[choice - 1].Value;
        }

        private static TerrainPreset PromptTerrain(float cellSizeMeters)
        {
            Console.WriteLine($"Terrain (slopes rise left->right; angles for {cellSizeMeters.ToString(CultureInfo.InvariantCulture)} m cells)");
            Console.WriteLine("  " + string.Join("  ", TerrainOptions.Select((o, i) =>
                o.RisePerCell == 0f
                    ? $"{i + 1}) {o.Label}"
                    : $"{i + 1}) {o.Label} ({o.RisePerCell} m/cell, {SlopeAngleDegrees(o.RisePerCell, cellSizeMeters):F1}°)")));
            int defaultIndex = Array.FindIndex(TerrainOptions, o => o.Value == DefaultTerrain) + 1;
            int choice = Prompt($"  [1-{TerrainOptions.Length}, default {defaultIndex}]: ", defaultIndex,
                s => TryParseMenu(s, TerrainOptions.Length),
                $"Must be a number between 1 and {TerrainOptions.Length}.");
            return TerrainOptions[choice - 1].Value;
        }

        /// <summary>
        /// Repeats the prompt until the input is empty (default) or parses successfully.
        /// </summary>
        private static T Prompt<T>(string prompt, T defaultValue, Func<string, T?> parse, string error) where T : struct
        {
            while (true)
            {
                Console.Write(prompt);
                string? input = Console.ReadLine();

                // End of input (e.g. redirected stdin): fall back to default.
                if (input is null)
                    return defaultValue;

                input = input.Trim();
                if (input.Length == 0)
                    return defaultValue;

                T? value = parse(input);
                if (value is not null)
                    return value.Value;

                Warn(error, indent: "  ");
            }
        }

        #endregion

        #region Parsing

        private static int? TryParseWindDir(string s) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0 && v <= 359 ? v : null;

        private static float? TryParseWindSpeed(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= 0 && float.IsFinite(v) ? v : null;

        private static StartPosition? TryParseStart(string s)
        {
            foreach (var o in StartOptions)
            {
                if (string.Equals(o.Arg, s, StringComparison.OrdinalIgnoreCase))
                    return o.Value;
            }
            return null;
        }

        private static TerrainPreset? TryParseTerrain(string s)
        {
            foreach (var o in TerrainOptions)
            {
                if (string.Equals(o.Arg, s, StringComparison.OrdinalIgnoreCase))
                    return o.Value;
            }
            return null;
        }

        private static float? TryParseTemperature(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= -30 && v <= 60 ? v : null;

        private static float? TryParseHumidity(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= 0 && v <= 100 ? v : null;

        private static float? TryParseCellSize(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0 && float.IsFinite(v) ? v : null;

        private static int? TryParseMenu(string s, int count) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 1 && v <= count ? v : null;

        #endregion

        #region Helpers

        private static string StartLabel(StartPosition p) => StartOptions.First(o => o.Value == p).Label;

        private static string TerrainLabel(TerrainPreset t) => TerrainOptions.First(o => o.Value == t).Label;

        private static double SlopeAngleDegrees(float risePerCell, float cellSizeMeters) =>
            Math.Atan(risePerCell / cellSizeMeters) * 180.0 / Math.PI;

        private static string CompassLabel(int degrees) =>
            CompassPoints[(int)Math.Round(degrees / 22.5, MidpointRounding.AwayFromZero) % 16];

        private static void Warn(string message, string indent = "")
        {
            var previous = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"{indent}! {message}");
            Console.ForegroundColor = previous;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Usage: dotnet run --project FireSim.Console -- [options]");
            Console.WriteLine("  --wind-dir <0-359>      Wind FROM direction, clockwise from north (0=N, 90=E)");
            Console.WriteLine("  --wind-speed <km/h>     Wind speed, >= 0");
            Console.WriteLine("  --temp <°C>             Air temperature, -30 to 60 (default 25)");
            Console.WriteLine("  --humidity <%>          Relative humidity, 0 to 100 (default 40)");
            Console.WriteLine("  --start <pos>           center | tl | tr | bl | br");
            Console.WriteLine("  --terrain <preset>      flat | gentle | moderate | steep  (rise 0/2/5/10 m per cell)");
            Console.WriteLine($"  --cell-size <metres>    Cell side length, > 0 (default {GridMap.DefaultCellSizeMeters}; not prompted)");
            Console.WriteLine("  --defaults              Don't prompt; use defaults for anything not given");
            Console.WriteLine("  --help                  Show this help");
            Console.WriteLine("Missing options are asked interactively.");
        }

        #endregion
    }
}

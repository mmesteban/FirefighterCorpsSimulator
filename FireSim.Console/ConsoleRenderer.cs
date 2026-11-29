using FireSim.Core.Models;
using FireSim.Core.Enums;
using FireSim.Core;
using FireSim.Core.Services;
using System;
using System.Runtime.InteropServices;
using System.Text;


namespace FireSim.ConsoleUI
{
    public enum OverlayMode
    {
        Fire,
        Height,
        Moisture,
        Vegetation,
        Heatmap
    }

    public static class ConsoleRenderer
    {
        /// <summary>
        /// Order the [C] key cycles through. The web app uses the same order
        /// (Fire, Vegetation, Elevation, Moisture, Heat) for its C / Shift+C shortcut.
        /// </summary>
        public static readonly OverlayMode[] CycleOrder =
        {
            OverlayMode.Fire,
            OverlayMode.Vegetation,
            OverlayMode.Height,
            OverlayMode.Moisture,
            OverlayMode.Heatmap,
        };

        /// <summary>Next (step = 1) or previous (step = -1) overlay in <see cref="CycleOrder"/>, wrapping around.</summary>
        public static OverlayMode Cycle(OverlayMode current, int step)
        {
            int i = Array.IndexOf(CycleOrder, current);
            if (i < 0) i = 0;
            int n = CycleOrder.Length;
            return CycleOrder[((i + step) % n + n) % n];
        }

        private readonly struct RgbColor
        {
            public readonly byte R, G, B;
            public RgbColor(byte r, byte g, byte b) { R = r; G = g; B = b; }

            public static bool operator ==(RgbColor a, RgbColor b) => a.R == b.R && a.G == b.G && a.B == b.B;
            public static bool operator !=(RgbColor a, RgbColor b) => !(a == b);
            public override bool Equals(object? obj) => obj is RgbColor other && this == other;
            public override int GetHashCode() => HashCode.Combine(R, G, B);
        }

        // Struct to hold char and char colour
        private struct ColoredChar
        {
            public char Character;
            public RgbColor Color;
        }

        // Palette matching the previous ConsoleColor scheme, expressed as RGB
        private static readonly RgbColor CyanColor = new(0, 255, 255);
        private static readonly RgbColor RedColor = new(255, 0, 0);
        private static readonly RgbColor DarkGrayColor = new(128, 128, 128);
        private static readonly RgbColor YellowColor = new(255, 255, 0);

        // Control points for a smooth heat gradient, one every 20 degrees,
        // following the same colour progression as the original discrete heatmap.
        private static readonly RgbColor[] HeatGradientStops =
        {
            new(0, 128, 0),     // 0   - Cool (dark green)
            new(0, 255, 0),     // 20  - Cool-moderate (green)
            new(128, 128, 0),   // 40  - Warming (dark yellow)
            new(255, 255, 0),   // 60  - Warm (yellow)
            new(128, 0, 0),     // 80  - Getting hot (dark red)
            new(255, 0, 0),     // 100 - Hot (red)
            new(255, 0, 255),   // 120 - Very hot (magenta)
            new(128, 0, 128),   // 140 - Extremely hot (dark magenta)
            new(0, 0, 128),     // 160 - Intense heat (dark blue)
            new(0, 0, 255),     // 180 - Maximum heat (blue)
            new(0, 128, 128),   // 200 - Beyond maximum (dark cyan)
            new(0, 255, 255),   // 220 - Extreme (cyan)
            new(192, 192, 192), // 240 - White hot approaching (gray)
            new(128, 128, 128), // 260 - Near white hot (dark gray)
            new(255, 255, 255), // 280 - White hot (white)
            new(255, 255, 255), // 300 - Maximum white hot (white)
        };
        private const float HeatGradientStep = 20f;

        private const string AnsiHome = "\x1b[H";
        private const string AnsiReset = "\x1b[0m";
        private const string AnsiClearToEol = "\x1b[K";
        private const string AnsiClearToEnd = "\x1b[J";

        private const int STD_OUTPUT_HANDLE = -11;
        private const uint ENABLE_VIRTUAL_TERMINAL_PROCESSING = 0x0004;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

        // Turns on ANSI/VT escape sequence support for classic Windows consoles
        // (Windows Terminal has it on by default, but conhost.exe needs this).
        public static void EnableAnsiSupport()
        {
            if (!OperatingSystem.IsWindows())
                return;

            var handle = GetStdHandle(STD_OUTPUT_HANDLE);
            if (handle != IntPtr.Zero && GetConsoleMode(handle, out uint mode))
            {
                SetConsoleMode(handle, mode | ENABLE_VIRTUAL_TERMINAL_PROCESSING);
            }
        }

        public static void Draw(Simulation simulation, OverlayMode overlayMode = OverlayMode.Fire, bool isPaused = false, string? setupSummary = null)
        {
            var frame = new StringBuilder();

            // Move cursor home instead of clearing; each line clears its own
            // trailing remainder below, so nothing is ever left over from a
            // previous, longer frame.
            frame.Append(AnsiHome);

            // Header and controls
            AppendColoredLine(frame, "", CyanColor);
            AppendColoredLine(frame, $"Overlay: {overlayMode} | {(isPaused ? "[PAUSED]" : "[PLAYING]")}", CyanColor);
            if (setupSummary is not null)
                AppendColoredLine(frame, $"Setup:   {setupSummary}", CyanColor);
            AppendColoredLine(frame, "", CyanColor);
            AppendColoredLine(frame, "[F] Fire  [V] Vegetation  [H] Height  [M] Moisture  [T] Heat  [C] Cycle (Shift+C back)  [SPACE] Pause  [→] Step", CyanColor);
            AppendColoredLine(frame, "-------------------------------------------------------------------------", CyanColor);
            AppendColoredLine(frame, "", CyanColor);

            // Display the map based on the selected overlay mode
            var map = simulation.Map;

            // Pre-calculate all colors and characters
            var mapData = new ColoredChar[map.Height, map.Width];

            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    var cell = map.Cells[x, y];

                    if (overlayMode == OverlayMode.Height)
                    {
                        mapData[y, x].Character = GetHeightChar(cell.Height, map);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                    else if (overlayMode == OverlayMode.Moisture)
                    {
                        mapData[y, x].Character = GetMoistureChar(cell.Moisture);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                    else if (overlayMode == OverlayMode.Heatmap)
                    {
                        // Digit = heat band (0: <20, 1: <40 ... 9: >=180), colour = smooth heat gradient
                        mapData[y, x].Character = GetHeatmapChar(cell.Heat);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                    else if (overlayMode == OverlayMode.Vegetation)
                    {
                        // Symbol and colour come from the fuel catalog entry, not from heat
                        var fuelColor = cell.Fuel.Color;
                        mapData[y, x].Character = cell.Fuel.Symbol;
                        mapData[y, x].Color = new RgbColor(fuelColor.R, fuelColor.G, fuelColor.B);
                    }
                    else //(overlayMode == OverlayMode.Fire)
                    {
                        mapData[y, x].Character = GetFireStateChar(cell.FireState);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                }
            }

            // Render with minimal color escape codes: only emit one when it changes
            RgbColor? currentColor = null;
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    var coloredChar = mapData[y, x];

                    if (currentColor is null || coloredChar.Color != currentColor.Value)
                    {
                        currentColor = coloredChar.Color;
                        AppendAnsiColor(frame, currentColor.Value);
                    }

                    frame.Append(coloredChar.Character);
                }

                frame.Append(AnsiReset).Append(AnsiClearToEol).Append('\n');
                currentColor = null;
            }

            // Display the statistics of the simulation
            AppendColoredLine(frame, "");
            var elapsed = simulation.ElapsedTime;
            AppendColoredLine(frame, $"Tick {simulation.CurrentTick}  |  Elapsed {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00} ({simulation.TickDurationSeconds:0} s/tick)  |  Cell {map.CellSizeMeters:0.#} m");

            AppendLabelledStat(frame, "Burning: ", simulation.GetBurningCells().ToString(), RedColor);
            AppendLabelledStat(frame, "Burned: ", simulation.GetBurnedCells().ToString(), DarkGrayColor);
            AppendLabelledStat(frame, "Heating: ", simulation.GetHeatingCells().ToString(), YellowColor);
            AppendLabelledStat(frame, "Cooling: ", simulation.GetCoolingCells().ToString(), CyanColor);

            AppendColoredLine(frame, "");
            AppendColoredLine(frame, "Wind stats:");
            AppendColoredLine(frame, $"Wind: {simulation.Weather.WindSpeed} km/h");
            AppendColoredLine(frame, $"Direction (engine, blowing toward; 0°=right, 90°=down): {simulation.Weather.WindDirectionDegrees}°");
            AppendColoredLine(frame, $"Max wind factor seen: {simulation.MaxWindFactorSeen}");
            AppendColoredLine(frame, $"Min wind factor seen: {simulation.MinWindFactorSeen}");

            AppendColoredLine(frame, "");
            AppendColoredLine(frame, "Weather & moisture:");
            float emcPercent = MoistureCalculator.GetEquilibriumMoistureContentPercent(simulation.Weather.Temperature, simulation.Weather.Humidity);
            AppendColoredLine(frame, $"Temperature: {simulation.Weather.Temperature:0.#} °C  |  Humidity: {simulation.Weather.Humidity:0.#} %  |  Equilibrium fuel moisture: {MoistureCalculator.ToNormalized(emcPercent):0.000} ({emcPercent:0.0} %)");
            AppendColoredLine(frame, $"Fuel moisture min / max: {map.MinMoisture:0.000} / {map.MaxMoisture:0.000}");

            // Wipe anything left over below the frame (e.g. after a terminal resize)
            frame.Append(AnsiClearToEnd);

            Console.Out.Write(frame.ToString());
        }

        private static void AppendAnsiColor(StringBuilder sb, RgbColor color)
        {
            sb.Append("\x1b[38;2;").Append(color.R).Append(';').Append(color.G).Append(';').Append(color.B).Append('m');
        }

        private static void AppendColoredLine(StringBuilder sb, string text, RgbColor? color = null)
        {
            if (color.HasValue)
            {
                AppendAnsiColor(sb, color.Value);
                sb.Append(text).Append(AnsiReset);
            }
            else
            {
                sb.Append(text);
            }

            sb.Append(AnsiClearToEol).Append('\n');
        }

        private static void AppendLabelledStat(StringBuilder sb, string label, string value, RgbColor valueColor)
        {
            sb.Append(label);
            AppendAnsiColor(sb, valueColor);
            sb.Append(value).Append(AnsiReset);
            sb.Append(AnsiClearToEol).Append('\n');
        }

        public static char GetFireStateChar(FireState fireState)
        {
            return fireState switch
            {
                FireState.Unburned => '.',
                FireState.Heating => 'H',
                FireState.Burning => 'F',
                FireState.Burned => 'x',
                FireState.Cooling => 'c',
                _ => '?'
            };
        }

        public static char GetHeightChar(float height, GridMap map)
        {
            // Character progression from sparse to dense (increasing visual "fullness")
            char[] heightChars = { ' ', '.', '·', ':', '-', '=', '+', '*', '#', '█' };

            float normalizedHeight = height - map.MinHeight;

            // Check each percentile threshold
            for (int i = 0; i < map.Heightpercentiles.Length; i++)
            {
                if (normalizedHeight < map.Heightpercentiles[i])
                {
                    return heightChars[i];
                }
            }

            // If height is in the top 10% (above all percentiles), return the densest character
            return heightChars[9];
        }

        public static char GetMoistureChar(float moisture)
        {
            //NOTE: Moisture always to be a float between the
            if (moisture < 0.1f) return '0';
            else if (moisture < 0.2f) return '1';
            else if (moisture < 0.3f) return '2';
            else if (moisture < 0.4f) return '3';
            else if (moisture < 0.5f) return '4';
            else if (moisture < 0.6f) return '5';
            else if (moisture < 0.7f) return '6';
            else if (moisture < 0.8f) return '7';
            else if (moisture < 0.9f) return '8';
            else return '9';
        }

        //Declares the char colour by the heat value of the cell.
        public static char GetHeatmapChar(float heat)
        {
            //NOTE: Heat always to be a float between the
            if (heat < 20f)
                return '0';
            else if (heat < 40f)
                return '1';
            else if (heat < 60f)
                return '2';
            else if (heat < 80f)
                return '3';
            else if (heat < 100f)
                return '4';
            else if (heat < 120f)
                return '5';
            else if (heat < 140f)
                return '6';
            else if (heat < 160f)
                return '7';
            else if (heat < 180f)
                return '8';
            else
                return '9';
        }

        // Smoothly interpolates between the heat gradient stops instead of
        // jumping between a fixed set of 16 named colors.
        private static RgbColor GetHeatmapColor(float heat)
        {
            float clamped = Math.Clamp(heat, 0f, (HeatGradientStops.Length - 1) * HeatGradientStep);

            int index = (int)(clamped / HeatGradientStep);
            if (index >= HeatGradientStops.Length - 1)
                return HeatGradientStops[^1];

            float t = (clamped - index * HeatGradientStep) / HeatGradientStep;

            var a = HeatGradientStops[index];
            var b = HeatGradientStops[index + 1];

            return new RgbColor(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t));
        }
    }
}

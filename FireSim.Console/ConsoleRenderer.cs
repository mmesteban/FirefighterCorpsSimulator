using FireSim.Core.Models;
using FireSim.Core.Enums;
using FireSim.Core;
using System;
using System.Text;


namespace FireSim.ConsoleUI
{
    public enum OverlayMode
    {
        Fire,
        Height,
        Moisture,
        Heatmap
    }

    public static class ConsoleRenderer 
    {
        //Struct to hold char and char colour
        private struct ColoredChar
        {
            public char Character;
            public ConsoleColor Color;
        }

        public static void Draw(Simulation simulation, OverlayMode overlayMode = OverlayMode.Fire, bool isPaused = false)
        {
            // Reset cursor to top-left instead of clearing
            Console.SetCursorPosition(0, 0);
            
            // Use StringBuilder for better performance
            var sb = new StringBuilder();

            // Display overlay mode and controls
            sb.AppendLine();
            sb.AppendLine($"Overlay: {overlayMode} | {(isPaused ? "[PAUSED]" : "[PLAYING]")}");
            sb.AppendLine();
            sb.AppendLine("[F] Fire  [H] Height  [M] Moisture  [SPACE] Pause  [→] Step");
            sb.AppendLine("-------------------------------------------------------------------------");
            sb.AppendLine();

            // Write header without color changes
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write(sb.ToString());
            Console.ResetColor();
            sb.Clear();

            //Display the map based on the selected overlay mode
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
                        //mapData[y, x].Color = GetHeightColor(cell.Height, map);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                    else if (overlayMode == OverlayMode.Moisture)
                    {
                        mapData[y, x].Character = GetMoistureChar(cell.Moisture);
                        //mapData[y, x].Color = GetMoistureColor(cell.Moisture);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);
                    }
                    else //(overlayMode == OverlayMode.Fire)
                    {
                        mapData[y, x].Character = GetFireStateChar(cell.FireState);
                        //mapData[y, x].Color = GetFireColor(cell.FireState);
                        mapData[y, x].Color = GetHeatmapColor(cell.Heat);

                    }
                }
            }

            // Render with minimal color changes
            ConsoleColor currentColor = ConsoleColor.White;
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    var coloredChar = mapData[y, x];
                    
                    // Only change color when needed
                    if (coloredChar.Color != currentColor)
                    {
                        // Write accumulated buffer first
                        if (sb.Length > 0)
                        {
                            Console.Write(sb.ToString());
                            sb.Clear();
                        }
                        
                        currentColor = coloredChar.Color;
                        Console.ForegroundColor = currentColor;
                    }
                    
                    sb.Append(coloredChar.Character);
                }
                
                sb.AppendLine();
            }
            
            // Write remaining buffer
            if (sb.Length > 0)
            {
                Console.Write(sb.ToString());
                sb.Clear();
            }

            Console.ResetColor();

            //Display the statistics of the simulation
            sb.AppendLine();
            sb.AppendLine($"Tick {simulation.CurrentTick}");
            sb.Append("Burning: ");
            Console.Write(sb.ToString());
            sb.Clear();
            
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write(simulation.GetBurningCells());
            Console.ResetColor();
            Console.WriteLine();
            
            sb.Append("Burned: ");
            Console.Write(sb.ToString());
            sb.Clear();
            
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write(simulation.GetBurnedCells());
            Console.ResetColor();
            Console.WriteLine();
            
            sb.Append("Heating: ");
            Console.Write(sb.ToString());
            sb.Clear();
            
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write(simulation.GetHeatingCells());
            Console.ResetColor();
            Console.WriteLine();

            sb.AppendLine();
            sb.AppendLine("Wind stats:");
            sb.AppendLine($"Wind: {simulation.Weather.WindSpeed} km/h");
            sb.AppendLine($"Direction: {simulation.Weather.WindDirectionDegrees}°");
            sb.AppendLine($"Max wind factor seen: {simulation.MaxWindFactorSeen}");
            sb.AppendLine($"Min wind factor seen: {simulation.MinWindFactorSeen}");
            
            Console.Write(sb.ToString());
        }

        private static ConsoleColor GetFireColor(FireState fireState)
        {
            return fireState switch
            {
                FireState.Unburned => ConsoleColor.Green,
                FireState.Heating => ConsoleColor.Yellow,
                FireState.Burning => ConsoleColor.Red,
                FireState.Burned => ConsoleColor.DarkGray,
                _ => ConsoleColor.White
            };
        }

        private static ConsoleColor GetHeightColor(float height, GridMap map)
        {
            float normalizedHeight = height - map.MinHeight;
            float heightRange = map.MaxHeight - map.MinHeight;
            float ratio = normalizedHeight / heightRange;

            // Color gradient from blue (low) to white (high)
            return ratio switch
            {
                < 0.2f => ConsoleColor.DarkBlue,
                < 0.4f => ConsoleColor.Blue,
                < 0.6f => ConsoleColor.Cyan,
                < 0.8f => ConsoleColor.Gray,
                _ => ConsoleColor.White
            };
        }

        private static ConsoleColor GetMoistureColor(float moisture)
        {
            // Color gradient from red (dry) to blue (wet)
            return moisture switch
            {
                < 0.2f => ConsoleColor.Red,
                < 0.4f => ConsoleColor.Yellow,
                < 0.6f => ConsoleColor.Green,
                < 0.8f => ConsoleColor.Cyan,
                _ => ConsoleColor.Blue
            };
        }

        public static char GetFireStateChar(FireState fireState)
        {
            return fireState switch
            {
                FireState.Unburned => '.',
                FireState.Heating => 'H',
                FireState.Burning => 'F',
                FireState.Burned => 'x',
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


        //TODO: implement the heat preview by colouring the char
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

        public static ConsoleColor GetHeatmapColor(float heat) 
        {
            return heat switch
            {
                < 20f => ConsoleColor.DarkGreen,     // 0-20: Cool (dark green)
                < 40f => ConsoleColor.Green,         // 20-40: Cool-moderate (green)
                < 60f => ConsoleColor.DarkYellow,    // 40-60: Warming (dark yellow)
                < 80f => ConsoleColor.Yellow,        // 60-80: Warm (yellow)
                < 100f => ConsoleColor.DarkRed,      // 80-100: Getting hot (dark red)
                < 120f => ConsoleColor.Red,          // 100-120: Hot (red)
                < 140f => ConsoleColor.Magenta,      // 120-140: Very hot (magenta)
                < 160f => ConsoleColor.DarkMagenta,  // 140-160: Extremely hot (dark magenta)
                < 180f => ConsoleColor.DarkBlue,     // 160-180: Intense heat (dark blue)
                < 200f => ConsoleColor.Blue,         // 180-200: Maximum heat (blue)
                < 220f => ConsoleColor.DarkCyan,     // 200-220: Beyond maximum (dark cyan)
                < 240f => ConsoleColor.Cyan,         // 220-240: Extreme (cyan)
                < 260f => ConsoleColor.Gray,         // 240-260: White hot approaching (gray)
                < 280f => ConsoleColor.DarkGray,     // 260-280: Near white hot (dark gray)
                < 300f => ConsoleColor.White,        // 280-300: White hot (white)
                _ => ConsoleColor.White              // 300+: Maximum white hot
            };
        }
    }
}


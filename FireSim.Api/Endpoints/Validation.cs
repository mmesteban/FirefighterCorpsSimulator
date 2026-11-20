using FireSim.Api.Contracts;
using FireSim.Core;

namespace FireSim.Api.Endpoints
{
    internal static class Validation
    {
        public static IResult Problem(string field, string message) =>
            Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

        public static string? CheckWeather(WeatherDto w)
        {
            if (!float.IsFinite(w.WindFromDegrees)) return "Wind direction must be a number of degrees.";
            if (!float.IsFinite(w.WindSpeedKmh) || w.WindSpeedKmh is < 0 or > 300) return "Wind speed must be between 0 and 300 km/h.";
            if (!float.IsFinite(w.TemperatureCelsius) || w.TemperatureCelsius is < -50 or > 60) return "Temperature must be between -50 and 60 °C.";
            if (!float.IsFinite(w.HumidityPercent) || w.HumidityPercent is < 0 or > 100) return "Humidity must be between 0 and 100 %.";
            return null;
        }

        public static string? CheckCells(IEnumerable<CellRef>? cells, GridMap map)
        {
            if (cells is null) return null;
            foreach (var c in cells)
                if (c is null || !map.IsValidCoordinate(c.X, c.Y))
                    return $"Cell {c?.X},{c?.Y} is outside the {map.Width}x{map.Height} grid.";
            return null;
        }
    }
}

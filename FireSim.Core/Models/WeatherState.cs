namespace FireSim.Core.Models
{
    public class WeatherState
    {
        public float WindSpeed { get; set; }
        public float WindDirectionDegrees { get; set; } // in degrees
        public float Temperature { get; set; } // in Celsius
        public float Humidity { get; set; } // in percentage



        public WeatherState(float windSpeed, float windDirection, float temperature, float humidity)
        {
            WindSpeed = windSpeed;
            WindDirectionDegrees = windDirection;
            Temperature = temperature;
            Humidity = humidity;
        }

        public WeatherState()
        {
            WindSpeed = 0f;
            WindDirectionDegrees = 0f;
            Temperature = 25f; // default temperature
            Humidity = 40f; // default humidity
        }
    }
}

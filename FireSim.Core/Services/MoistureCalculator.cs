namespace FireSim.Core.Services;

public static class MoistureCalculator
{
    /// <summary>
    /// Heat-transfer multiplier for the target cell's moisture, relative to its fuel's
    /// moisture of extinction: 1 when dry, falling linearly to 0 at (or above) extinction.
    /// </summary>
    public static float GetMoistureFactor(float moisture, float moistureOfExtinction)
    {
        if (moistureOfExtinction <= 0f)
            return 0f;

        return Math.Clamp(1f - moisture / moistureOfExtinction, 0f, 1f);
    }
}

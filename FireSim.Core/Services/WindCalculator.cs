namespace FireSim.Core.Services;

public static class WindCalculator
{
    /// <summary>
    /// Converts a meteorological "from" direction (degrees clockwise from north; north = top of the grid,
    /// row y = 0) to the engine's convention (0° = blowing toward +x / east, 90° = toward +y / south).
    /// Blowing toward = from + 180; compass to engine = -90; total = from + 90. Result in [0, 360).
    /// </summary>
    public static float FromMeteorologicalDegrees(float windFromDegrees)
    {
        float engine = (windFromDegrees + 90f) % 360f;
        return engine < 0 ? engine + 360f : engine;
    }

    /// <summary>
    /// Creates a wind vector alignment calculationbetween source and target coords.
    /// Target downwind = 1
    /// Taget  crosswind = 0
    /// Target upwind = -1
    /// </summary>
    /// <param name="sourceX"></param>
    /// <param name="sourceY"></param>
    /// <param name="targetX"></param>
    /// <param name="targetY"></param>
    /// <param name="windDirectionDegrees"></param>
    /// <param name="windSpeed"></param>
    /// <returns></returns>
    public static float GetWindFactor(
        int sourceX,
        int sourceY,
        int targetX,
        int targetY,
        float windDirectionDegrees,
        float windSpeed)
    {
        float dx = targetX - sourceX;
        float dy = targetY - sourceY;

        float length = MathF.Sqrt(dx * dx + dy * dy);

        if (length == 0)
            return 1f;

        dx /= length;
        dy /= length;

        float radians =MathF.PI *windDirectionDegrees /180f;

        float windX =MathF.Cos(radians);

        float windY =MathF.Sin(radians);

        float alignment =dx * windX + dy * windY;

        float windStrength =windSpeed / 50f;

        var result =  1f +alignment * windStrength;

        //Clamp so we never get too much wind effect, or negative effect.
        // TODO: Tune the clamping values
        return Math.Clamp(result, 0.25f, 2.5f);
    }
}
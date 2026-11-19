namespace FireSim.Core.Services;

/// <summary>
/// Fuel moisture functions. Cell moisture is normalised 0-1 as fuel moisture content (FMC)
/// divided by the fibre saturation point (<see cref="FiberSaturationPercent"/>).
/// </summary>
public static class MoistureCalculator
{
    /// <summary>Fuel moisture content (%) that maps to normalised moisture 1.</summary>
    public const float FiberSaturationPercent = 35f;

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

    /// <summary>
    /// Dead-fuel equilibrium moisture content in percent (Simard 1968, as used by the US NFDRS),
    /// from air temperature (°C) and relative humidity (%).
    /// </summary>
    public static float GetEquilibriumMoistureContentPercent(float temperatureCelsius, float relativeHumidityPercent)
    {
        float rh = Math.Clamp(relativeHumidityPercent, 0f, 100f);
        float tF = temperatureCelsius * 9f / 5f + 32f;

        float emc;
        if (rh < 10f)
            emc = 0.03229f + 0.281073f * rh - 0.000578f * rh * tF;
        else if (rh < 50f)
            emc = 2.22749f + 0.160107f * rh - 0.01478f * tF;
        else
            emc = 21.0606f + 0.005565f * rh * rh - 0.00035f * rh * tF - 0.483199f * rh;

        return MathF.Max(emc, 0f);
    }

    /// <summary>Equilibrium moisture on the simulator's normalised 0-1 scale.</summary>
    public static float GetEquilibriumMoisture(float temperatureCelsius, float relativeHumidityPercent) =>
        ToNormalized(GetEquilibriumMoistureContentPercent(temperatureCelsius, relativeHumidityPercent));

    public static float ToNormalized(float moistureContentPercent) =>
        Math.Clamp(moistureContentPercent / FiberSaturationPercent, 0f, 1f);

    public static float ToPercent(float normalizedMoisture) => normalizedMoisture * FiberSaturationPercent;

    /// <summary>
    /// Time-lag response: moves the current moisture toward the target by the fraction
    /// 1 - exp(-dt / timeLag). A time lag of 0 (or less) means the fuel does not respond.
    /// </summary>
    public static float RelaxTowards(float current, float target, float elapsedSeconds, float timeLagHours)
    {
        if (timeLagHours <= 0f || elapsedSeconds <= 0f)
            return current;

        float fraction = 1f - MathF.Exp(-elapsedSeconds / (timeLagHours * 3600f));
        return current + (target - current) * fraction;
    }

    /// <summary>
    /// Moisture driven off by fire heat received this tick: dryingPerHeatUnit * heatReceived,
    /// never taking the moisture below 0.
    /// </summary>
    public static float ApplyFireDrying(float moisture, float heatReceived, float dryingPerHeatUnit) =>
        MathF.Max(0f, moisture - MathF.Max(0f, heatReceived) * dryingPerHeatUnit);
}

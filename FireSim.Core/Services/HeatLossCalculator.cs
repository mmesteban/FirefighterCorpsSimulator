namespace FireSim.Core.Services;

public static class HeatLossCalculator
{
    /// <summary>
    /// Heat below this value is snapped to 0, so cooling cells eventually return to Unburned.
    /// </summary>
    public const float MinimumHeat = 0.5f;

    /// <summary>
    /// Newton-style cooling: the cell loses a fixed fraction of its heat every tick.
    /// Returns the heat remaining after one tick (never below 0; snapped to 0 under <see cref="MinimumHeat"/>).
    /// </summary>
    public static float ApplyCooling(float heat, float coolingRatePerTick)
    {
        float cooled = heat * (1f - Math.Clamp(coolingRatePerTick, 0f, 1f));
        return cooled < MinimumHeat ? 0f : cooled;
    }
}

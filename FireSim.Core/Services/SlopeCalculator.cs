namespace FireSim.Core.Services;

public static class SlopeCalculator
{
    /// <summary>Slope coefficient per degree, from Alexandridis et al. (2008) cellular-automaton wildfire model.</summary>
    public const float SlopeCoefficientPerDegree = 0.078f;
    /// <summary>Downhill floor (reached at ~9°) so a backing fire keeps creeping downslope instead of stopping.</summary>
    public const float MinFactor = 0.5f;
    public const float MaxFactor = 3f;

    /// <summary>
    /// Slope factor from the terrain angle between source and target: exp(a * theta),
    /// theta = atan(deltaHeight / horizontalDistance) in degrees (positive uphill).
    /// Uphill boosts spread, downhill dampens it; flat ground gives 1.
    /// Clamped to [<see cref="MinFactor"/>, <see cref="MaxFactor"/>] so cliffs don't explode the heat transfer.
    /// </summary>
    public static float GetSlopeFactor(float sourceHeight, float targetHeight, float horizontalDistanceMeters)
    {
        if (horizontalDistanceMeters <= 0f)
            return 1f;

        float angleDegrees = GetSlopeAngleDegrees(sourceHeight, targetHeight, horizontalDistanceMeters);
        float factor = MathF.Exp(SlopeCoefficientPerDegree * angleDegrees);
        return Math.Clamp(factor, MinFactor, MaxFactor);
    }

    /// <summary>Terrain angle in degrees from source to target: positive uphill, negative downhill.</summary>
    public static float GetSlopeAngleDegrees(float sourceHeight, float targetHeight, float horizontalDistanceMeters) =>
        MathF.Atan((targetHeight - sourceHeight) / horizontalDistanceMeters) * 180f / MathF.PI;
}

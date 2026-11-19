namespace FireSim.Core.Services;

public static class DistanceCalculator
{
    /// <summary>
    /// Horizontal centre-to-centre distance in metres between two cells
    /// (cell size for orthogonal neighbours, cell size * sqrt(2) for diagonal ones).
    /// </summary>
    public static float GetDistanceMeters(int sourceX, int sourceY, int targetX, int targetY, float cellSizeMeters)
    {
        float dx = targetX - sourceX;
        float dy = targetY - sourceY;
        return MathF.Sqrt(dx * dx + dy * dy) * cellSizeMeters;
    }

    /// <summary>
    /// Heat attenuation with distance, relative to an orthogonal neighbour (factor 1).
    /// Uses an inverse-square falloff: a diagonal neighbour (sqrt(2) cells away) gets 0.5.
    /// </summary>
    public static float GetDistanceFactor(float distanceMeters, float cellSizeMeters)
    {
        if (distanceMeters <= 0f || cellSizeMeters <= 0f)
            return 1f;

        float distanceInCells = distanceMeters / cellSizeMeters;
        return 1f / (distanceInCells * distanceInCells);
    }
}

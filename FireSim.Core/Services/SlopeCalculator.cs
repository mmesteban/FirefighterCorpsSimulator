namespace FireSim.Core.Services;

public static class SlopeCalculator
{
    /// <summary>
    /// Represents a slope factor based on the difference in height between source and target cells.
    /// Fire travels upwards. 
    /// Upward cell factor: 1.5 (example)
    /// Same height cell factor: 1 (example)
    /// Downwards cell factor: 0.5 (example)
    /// </summary>
    /// <param name="sourceHeight"></param>
    /// <param name="targetHeight"></param>
    /// <returns></returns>
    public static float GetSlopeFactor(float sourceHeight,float targetHeight)
    {
        float delta = targetHeight - sourceHeight;

        float factor =1f +(delta * 0.05f);
        //TODO : Tune the clamping
        return Math.Clamp(factor,0.4f,1.5f);
    }
}
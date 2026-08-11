namespace FireSim.Core.Services;

public static class MoistureCalculator
{
    public static float GetMoistureFactor(float moisture)
    {
        float factor =1f -(moisture * 0.9f);

        //return Math.Clamp(factor, 0.1f, 1f);
        // There is no real need to clamp it down. 
        // Moisture is a float between 0 and 1.
        return factor;
    }
}
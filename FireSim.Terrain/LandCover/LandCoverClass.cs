namespace FireSim.Terrain.LandCover
{
    /// <summary>
    /// Land-cover classes used by the terrain layer. Numeric values match the ESA WorldCover legend,
    /// so WorldCover pixels convert directly. Other products (e.g. CORINE) should translate to these.
    /// </summary>
    public enum LandCoverClass : byte
    {
        Unknown = 0,
        TreeCover = 10,
        Shrubland = 20,
        Grassland = 30,
        Cropland = 40,
        BuiltUp = 50,
        BareOrSparse = 60,
        SnowAndIce = 70,
        PermanentWater = 80,
        HerbaceousWetland = 90,
        Mangroves = 95,
        MossAndLichen = 100,
    }

    public static class LandCoverClassExtensions
    {
        /// <summary>Converts a raw raster value to a class; unrecognised values become <see cref="LandCoverClass.Unknown"/>.</summary>
        public static LandCoverClass FromRaw(int value) =>
            value is >= 0 and <= 255 && Enum.IsDefined((LandCoverClass)value)
                ? (LandCoverClass)value
                : LandCoverClass.Unknown;
    }
}

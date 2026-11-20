namespace FireSim.Terrain
{
    /// <summary>
    /// How much real detail sits behind a <see cref="TerrainGrid"/>, so a UI can tell the user when the
    /// chosen cell size is finer than the data (e.g. 5 m cells over a 30 m DEM and 10 m land cover).
    /// Finer cells still work: heights are interpolated smoothly between DEM pixels and land cover
    /// repeats each source pixel over the cells it covers; no detail is invented.
    /// </summary>
    /// <param name="CellSizeMeters">Grid cell size.</param>
    /// <param name="ElevationMeters">Pixel size of the elevation source.</param>
    /// <param name="LandCoverMeters">Pixel size of the land-cover source.</param>
    /// <param name="LandCoverSamplesPerAxis">Land-cover samples taken per cell side (majority vote over their square).</param>
    public sealed record TerrainResolution(
        double CellSizeMeters,
        double ElevationMeters,
        double LandCoverMeters,
        int LandCoverSamplesPerAxis)
    {
        /// <summary>Cells are smaller than the DEM pixels: heights between them are interpolated.</summary>
        public bool CellsFinerThanElevation => CellSizeMeters < ElevationMeters;

        /// <summary>Cells are smaller than the land-cover pixels: vegetation appears in blocks of source pixels.</summary>
        public bool CellsFinerThanLandCover => CellSizeMeters < LandCoverMeters;
    }
}

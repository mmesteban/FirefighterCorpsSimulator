namespace FireSim.Terrain.Geo
{
    /// <summary>A WGS84 geographic position in decimal degrees.</summary>
    public readonly record struct GeoPoint(double Latitude, double Longitude)
    {
        public override string ToString() =>
            FormattableString.Invariant($"({Latitude:F6}, {Longitude:F6})");
    }
}

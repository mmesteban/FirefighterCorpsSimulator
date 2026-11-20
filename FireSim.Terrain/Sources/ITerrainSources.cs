using FireSim.Terrain.Geo;
using FireSim.Terrain.LandCover;

namespace FireSim.Terrain.Sources
{
    /// <summary>Provides terrain height for arbitrary positions.</summary>
    public interface IElevationSource
    {
        /// <summary>Ground size of one source pixel in metres: the finest real height detail available.</summary>
        double ElevationResolutionMeters { get; }

        /// <summary>Height above sea level in metres for each point, in the same order. Never NaN.</summary>
        Task<float[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default);
    }

    /// <summary>Provides the land-cover class at arbitrary positions.</summary>
    public interface ILandCoverSource
    {
        /// <summary>Ground size of one source pixel in metres: the finest real land-cover detail available.</summary>
        double LandCoverResolutionMeters { get; }

        /// <summary>Land-cover class for each point, in the same order.</summary>
        Task<LandCoverClass[]> GetLandCoverAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default);
    }
}

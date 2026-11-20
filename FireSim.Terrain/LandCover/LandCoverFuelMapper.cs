using FireSim.Core.Models;

namespace FireSim.Terrain.LandCover
{
    /// <summary>
    /// Translates land-cover classes into <see cref="FuelCatalog"/> ids.
    /// The default table only uses the built-in fuels; pass overrides once more specific
    /// fuel types (cropland, wetland, urban…) are registered in the catalog.
    /// </summary>
    public sealed class LandCoverFuelMapper
    {
        public static IReadOnlyDictionary<LandCoverClass, string> DefaultTable { get; } = new Dictionary<LandCoverClass, string>
        {
            [LandCoverClass.TreeCover] = FuelCatalog.PineForest.Id,
            [LandCoverClass.Shrubland] = FuelCatalog.Shrub.Id,
            [LandCoverClass.Grassland] = FuelCatalog.Grass.Id,
            [LandCoverClass.Cropland] = FuelCatalog.Grass.Id,        // cured crops / stubble behave like grass
            [LandCoverClass.BuiltUp] = FuelCatalog.Rock.Id,          // non-burnable until an urban fuel exists
            [LandCoverClass.BareOrSparse] = FuelCatalog.Rock.Id,
            [LandCoverClass.SnowAndIce] = FuelCatalog.Water.Id,
            [LandCoverClass.PermanentWater] = FuelCatalog.Water.Id,
            [LandCoverClass.HerbaceousWetland] = FuelCatalog.Water.Id, // TODO: grass + high GroundMoisture
            [LandCoverClass.Mangroves] = FuelCatalog.Shrub.Id,
            [LandCoverClass.MossAndLichen] = FuelCatalog.Grass.Id,
            [LandCoverClass.Unknown] = FuelCatalog.Rock.Id,
        };

        private readonly Dictionary<LandCoverClass, string> _table;

        public LandCoverFuelMapper(IReadOnlyDictionary<LandCoverClass, string>? overrides = null)
        {
            _table = new Dictionary<LandCoverClass, string>(DefaultTable);
            if (overrides is null) return;

            foreach (var (cls, fuelId) in overrides)
            {
                if (!FuelCatalog.TryGet(fuelId, out _))
                    throw new ArgumentException($"Fuel id '{fuelId}' for {cls} is not registered in FuelCatalog.", nameof(overrides));
                _table[cls] = fuelId;
            }
        }

        public string GetFuelId(LandCoverClass landCover) =>
            _table.TryGetValue(landCover, out var id) ? id : _table[LandCoverClass.Unknown];
    }
}

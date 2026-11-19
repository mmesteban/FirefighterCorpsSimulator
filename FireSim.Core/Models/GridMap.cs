using FireSim.Core.Models;

namespace FireSim.Core
{
    public class GridMap
    {
        public int Width { get; }
        public int Height { get; }
        public Cell[,] Cells { get; }

        /// <summary>
        /// Side length of one (square) cell in metres. Used for slope angles and distance attenuation.
        /// Default 30 m, typical of DEM / Landsat-derived land-cover rasters.
        /// </summary>
        public float CellSizeMeters { get; }
        public const float DefaultCellSizeMeters = 30f;

        // Height statistics used by the height overlay.
        // Call RecomputeHeightStats() after changing cell heights, otherwise these are stale.
        public float MaxHeight { get; private set; }
        public float MinHeight { get; private set; }
        public float[] Heightpercentiles { get; private set; } = Array.Empty<float>();

        //Lambda definition: will be calculated each time the property is accessed.
        //TODO: Consider caching these values if performance becomes an issue.
        public float MinMoisture => Cells.Cast<Cell>().Min(c => c.Moisture);
        public float MaxMoisture=> Cells.Cast<Cell>().Max(c => c.Moisture);

        #region constructor
        public GridMap(int width, int height, float cellSizeMeters = DefaultCellSizeMeters)
        {
            if (cellSizeMeters <= 0f || !float.IsFinite(cellSizeMeters))
                throw new ArgumentOutOfRangeException(nameof(cellSizeMeters), "Cell size must be a positive number of metres.");

            Width = width;
            Height = height;
            CellSizeMeters = cellSizeMeters;

            Cells = new Cell[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    Cells[x, y] = new Cell(x, y);
                }
            }

            RecomputeHeightStats();
        }
        #endregion

        #region public methods
        /// <summary>
        /// Recalculates MinHeight, MaxHeight and Heightpercentiles from the current cell heights.
        /// Must be called after terrain heights are assigned.
        /// </summary>
        public void RecomputeHeightStats()
        {
            MaxHeight = Cells.Cast<Cell>().Max(c => c.Height);
            MinHeight = Cells.Cast<Cell>().Min(c => c.Height);

            float heightRange = MaxHeight - MinHeight;
            Heightpercentiles = new float[9];
            for (int i = 0; i < Heightpercentiles.Length; i++)
            {
                Heightpercentiles[i] = heightRange * (i + 1) * 0.1f;
            }
        }

        public bool IsValidCoordinate(int x, int y)
        {
            return x >= 0 &&
                   y >= 0 &&
                   x < Width &&
                   y < Height;
        }

        public Cell GetCell(int x, int y)
        {
            return Cells[x, y];
        }

        public IEnumerable<Cell> GetNeighbours(int x, int y)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                        continue;

                    int nx = x + dx;
                    int ny = y + dy;

                    if (!IsValidCoordinate(nx, ny))
                        continue;

                    yield return Cells[nx, ny];
                }
            }
        }

        #endregion
    }
}


using FireSim.Core.Models;

namespace FireSim.Core
{
    public class GridMap
    {
        public int Width { get; }
        public int Height { get; }
        public Cell[,] Cells { get; }

        //Lazy initialization: first time accessing the property, it will calculate the value and store it for future access.
        public readonly float MaxHeight;
        public readonly float MinHeight;
        public readonly float[] Heightpercentiles;

        //Lambda definition: will be calculated each time the property is accessed.
        //TODO: Consider caching these values if performance becomes an issue.
        public float MinMoisture => Cells.Cast<Cell>().Min(c => c.Moisture);
        public float MaxMoisture=> Cells.Cast<Cell>().Max(c => c.Moisture);

        #region constructor
        public GridMap(int width, int height)
        {
            Width = width;
            Height = height;

            Cells = new Cell[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    Cells[x, y] = new Cell(x, y);
                }
            }

            MaxHeight = Cells.Cast<Cell>().Max(c => c.Height);
            MinHeight = Cells.Cast<Cell>().Min(c => c.Height);
            
            float heightRange = MaxHeight - MinHeight;
            Heightpercentiles = new float[]
            {
                heightRange * 0.1f,
                heightRange * 0.2f,
                heightRange * 0.3f,
                heightRange * 0.4f,
                heightRange * 0.5f,
                heightRange * 0.6f,
                heightRange * 0.7f,
                heightRange * 0.8f,
                heightRange * 0.9f
            };

        }
        #endregion

        #region public methods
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


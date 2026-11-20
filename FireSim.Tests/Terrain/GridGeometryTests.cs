using FireSim.Terrain.Geo;

namespace FireSim.Tests.Terrain
{
    public class GridGeometryTests
    {
        /// <summary>Great-circle distance on a sphere; good to ~0.5 % which is enough to check spacing.</summary>
        private static double DistanceMeters(GeoPoint a, GeoPoint b)
        {
            const double R = 6_371_008.8;
            double dLat = (b.Latitude - a.Latitude) * Math.PI / 180, dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
            double h = Math.Pow(Math.Sin(dLat / 2), 2) +
                       Math.Cos(a.Latitude * Math.PI / 180) * Math.Cos(b.Latitude * Math.PI / 180) * Math.Pow(Math.Sin(dLon / 2), 2);
            return 2 * R * Math.Asin(Math.Sqrt(h));
        }

        [Theory]
        [InlineData(0.0, 10.0)]
        [InlineData(40.75, -4.03)]
        [InlineData(-33.9, 18.4)]
        [InlineData(68.0, 20.0)]
        public void Neighbouring_cell_centres_are_one_cell_apart(double lat, double lon)
        {
            var g = new GridGeometry(new GridRequest(new GeoPoint(lat, lon), 200, 150, 30));

            foreach (var (x, y) in new[] { (0, 0), (100, 75), (199, 149), (0, 149) })
            {
                var c = g.GetCellCenter(x, y);
                if (x + 1 < g.Width) Assert.InRange(DistanceMeters(c, g.GetCellCenter(x + 1, y)), 29.8, 30.2);
                if (y + 1 < g.Height) Assert.InRange(DistanceMeters(c, g.GetCellCenter(x, y + 1)), 29.8, 30.2);
            }
        }

        [Fact]
        public void Cell_zero_is_north_west_and_y_grows_south()
        {
            var center = new GeoPoint(40, -4);
            var g = new GridGeometry(new GridRequest(center, 10, 6, 100));

            var origin = g.GetCellCenter(0, 0);
            Assert.True(origin.Latitude > center.Latitude);
            Assert.True(origin.Longitude < center.Longitude);
            Assert.True(g.GetCellCenter(0, 1).Latitude < origin.Latitude);
            Assert.True(g.GetCellCenter(1, 0).Longitude > origin.Longitude);
        }

        [Fact]
        public void Grid_is_centred_on_the_request_point()
        {
            var center = new GeoPoint(-12.5, 130.8);
            var g = new GridGeometry(new GridRequest(center, 9, 9, 50));

            var middle = g.GetCellCenter(4, 4);
            Assert.Equal(center.Latitude, middle.Latitude, 9);
            Assert.Equal(center.Longitude, middle.Longitude, 9);
            Assert.InRange(DistanceMeters(g.NorthWest, g.NorthEast), 448, 452);
        }

        [Fact]
        public void Cell_centres_are_row_major()
        {
            var g = new GridGeometry(new GridRequest(new GeoPoint(10, 10), 4, 3, 30));
            var all = g.GetCellCenters();

            Assert.Equal(12, all.Length);
            Assert.Equal(g.GetCellCenter(3, 0), all[3]);
            Assert.Equal(g.GetCellCenter(1, 2), all[2 * 4 + 1]);
        }

        [Theory]
        [InlineData(86, 0, 10, 10, 30)]
        [InlineData(0, 181, 10, 10, 30)]
        [InlineData(0, 0, 0, 10, 30)]
        [InlineData(0, 0, 10, 1001, 30)]
        [InlineData(0, 0, 10, 10, 0)]
        [InlineData(0, 0, 1000, 10, 60)] // 60 km extent
        public void Invalid_requests_are_rejected(double lat, double lon, int w, int h, float cell)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridRequest(new GeoPoint(lat, lon), w, h, cell));
        }
    }
}

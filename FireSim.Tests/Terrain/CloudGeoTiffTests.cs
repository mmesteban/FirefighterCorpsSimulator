using FireSim.Terrain.Geo;
using FireSim.Terrain.GeoTiff;

namespace FireSim.Tests.Terrain
{
    public class CloudGeoTiffTests
    {
        private const string Url = "https://example.test/raster.tif";
        private const double OriginLon = 10, OriginLat = 50, Pixel = 0.01;

        private static async Task<(CloudGeoTiff Tiff, FakeRangeHandler Handler)> Open(byte[] file, string? cacheDir = null)
        {
            var handler = new FakeRangeHandler(new() { [Url] = file });
            var reader = new HttpRangeReader(new HttpClient(handler), cacheDir);
            var tiff = await CloudGeoTiff.OpenAsync(reader, new Uri(Url));
            return (tiff!, handler);
        }

        /// <summary>Centre of pixel (col, row) in the test rasters.</summary>
        private static GeoPoint PixelCenter(double col, double row) =>
            new(OriginLat - (row + 0.5) * Pixel, OriginLon + (col + 0.5) * Pixel);

        [Fact]
        public async Task Reads_header_and_georeferencing()
        {
            byte[] file = TestTiff.Build(40, 24, 16, (c, r) => 1, asFloat: false, OriginLon, OriginLat, Pixel, noData: "0");
            var (tiff, _) = await Open(file);

            Assert.Equal(40, tiff.Width);
            Assert.Equal(24, tiff.Height);
            Assert.Equal(16, tiff.TileWidth);
            Assert.Equal(OriginLon, tiff.OriginLongitude, 9);
            Assert.Equal(OriginLat, tiff.OriginLatitude, 9);
            Assert.Equal(0f, tiff.NoData);
        }

        [Fact]
        public async Task Nearest_sampling_picks_the_right_pixel_across_tiles()
        {
            // Value encodes the pixel: 1 + col + 40 * row (fits a byte for the sampled pixels).
            byte[] file = TestTiff.Build(40, 24, 16, (c, r) => (1 + c + 40 * r) % 256, asFloat: false, OriginLon, OriginLat, Pixel);
            var (tiff, _) = await Open(file);

            var points = new[] { PixelCenter(0, 0), PixelCenter(17, 0), PixelCenter(3, 5), PixelCenter(39, 1), PixelCenter(-1, 0), PixelCenter(0, 30) };
            float[] values = await tiff.SampleAsync(points, RasterSampling.Nearest);

            Assert.Equal(1f, values[0]);
            Assert.Equal(18f, values[1]);   // second tile across
            Assert.Equal(204f, values[2]);  // 1 + 3 + 200
            Assert.Equal(80f, values[3]);   // last column, partial edge tile
            Assert.True(float.IsNaN(values[4])); // west of raster
            Assert.True(float.IsNaN(values[5])); // south of raster
        }

        [Fact]
        public async Task NoData_pixels_become_NaN()
        {
            byte[] file = TestTiff.Build(16, 16, 16, (c, r) => c < 4 ? 0 : 7, asFloat: false, OriginLon, OriginLat, Pixel, noData: "0");
            var (tiff, _) = await Open(file);

            float[] values = await tiff.SampleAsync(new[] { PixelCenter(1, 1), PixelCenter(8, 1) }, RasterSampling.Nearest);

            Assert.True(float.IsNaN(values[0]));
            Assert.Equal(7f, values[1]);
        }

        [Fact]
        public async Task Float_predictor_and_bilinear_interpolation()
        {
            // Plane z = 100 + 2.5*col - 1.25*row at pixel centres: bilinear must reproduce it exactly.
            byte[] file = TestTiff.Build(40, 40, 16, (c, r) => 100 + 2.5f * c - 1.25f * r, asFloat: true, OriginLon, OriginLat, Pixel);
            var (tiff, _) = await Open(file);

            var points = new[] { PixelCenter(5, 5), PixelCenter(15.5, 20.25), PixelCenter(30.1, 2.7) };
            float[] exact = await tiff.SampleAsync(points, RasterSampling.Nearest);
            float[] smooth = await tiff.SampleAsync(points, RasterSampling.Bilinear);

            Assert.Equal(100 + 12.5f - 6.25f, exact[0], 3);
            Assert.Equal(100 + 2.5 * 15.5 - 1.25 * 20.25, smooth[1], 3); // straddles a tile boundary
            Assert.Equal(100 + 2.5 * 30.1 - 1.25 * 2.7, smooth[2], 3);
        }

        [Fact]
        public async Task Only_needed_tiles_are_downloaded_once()
        {
            byte[] file = TestTiff.Build(64, 64, 16, (c, r) => 5, asFloat: false, OriginLon, OriginLat, Pixel);
            var (tiff, handler) = await Open(file);
            int afterHeader = handler.RequestCount;

            await tiff.SampleAsync(new[] { PixelCenter(1, 1), PixelCenter(2, 2) }, RasterSampling.Nearest);
            await tiff.SampleAsync(new[] { PixelCenter(3, 3) }, RasterSampling.Nearest);

            Assert.Equal(1, handler.RequestCount - afterHeader); // 1 of 16 tiles, fetched once
        }

        [Fact]
        public async Task Disk_cache_serves_repeat_reads_without_network()
        {
            string cacheDir = Path.Combine(Path.GetTempPath(), "firesim-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                byte[] file = TestTiff.Build(32, 32, 16, (c, r) => 9, asFloat: false, OriginLon, OriginLat, Pixel);
                var (first, _) = await Open(file, cacheDir);
                await first.SampleAsync(new[] { PixelCenter(1, 1) }, RasterSampling.Nearest);

                var (second, handler) = await Open(file, cacheDir);
                float[] v = await second.SampleAsync(new[] { PixelCenter(1, 1) }, RasterSampling.Nearest);

                Assert.Equal(9f, v[0]);
                Assert.Equal(0, handler.RequestCount);
            }
            finally
            {
                if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, recursive: true);
            }
        }

        [Fact]
        public async Task Missing_file_opens_as_null()
        {
            var reader = new HttpRangeReader(new HttpClient(new FakeRangeHandler(new())));
            Assert.Null(await CloudGeoTiff.OpenAsync(reader, new Uri(Url)));
        }
    }
}

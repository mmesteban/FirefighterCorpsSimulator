using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using FireSim.Terrain.Geo;

namespace FireSim.Terrain.GeoTiff
{
    public enum RasterSampling
    {
        /// <summary>Value of the pixel containing the point. Use for categorical rasters (land cover).</summary>
        Nearest,
        /// <summary>Bilinear interpolation between the four surrounding pixel centres. Use for elevation.</summary>
        Bilinear,
    }

    /// <summary>
    /// Minimal reader for a remote, tiled, single-band GeoTIFF in geographic coordinates (EPSG:4326),
    /// such as a Cloud-Optimized GeoTIFF on S3. Only the header and the tiles that are actually
    /// sampled are downloaded. Georeferencing comes from the ModelTiepoint and ModelPixelScale tags,
    /// interpreted as pixel-is-area (tiepoint = outer corner of the top-left pixel).
    /// </summary>
    public sealed class CloudGeoTiff
    {
        private const int HeaderProbeBytes = 16 * 1024;
        private const int MaxConcurrentTileDownloads = 4;

        private const ushort TagImageWidth = 256;
        private const ushort TagImageLength = 257;
        private const ushort TagBitsPerSample = 258;
        private const ushort TagCompression = 259;
        private const ushort TagSamplesPerPixel = 277;
        private const ushort TagPlanarConfiguration = 284;
        private const ushort TagPredictor = 317;
        private const ushort TagTileWidth = 322;
        private const ushort TagTileLength = 323;
        private const ushort TagTileOffsets = 324;
        private const ushort TagTileByteCounts = 325;
        private const ushort TagSampleFormat = 339;
        private const ushort TagModelPixelScale = 33550;
        private const ushort TagModelTiepoint = 33922;
        private const ushort TagGdalNoData = 42113;

        private readonly HttpRangeReader _reader;
        private readonly long[] _tileOffsets;
        private readonly long[] _tileByteCounts;
        private readonly ConcurrentDictionary<int, Lazy<Task<float[]?>>> _tiles = new();
        private readonly SemaphoreSlim _downloadGate = new(MaxConcurrentTileDownloads);

        public Uri Uri { get; }
        public int Width { get; }
        public int Height { get; }
        public int TileWidth { get; }
        public int TileHeight { get; }
        public int Compression { get; }
        public int Predictor { get; }
        public int SampleFormat { get; }
        public int BitsPerSample { get; }
        /// <summary>Longitude of the raster's west edge.</summary>
        public double OriginLongitude { get; }
        /// <summary>Latitude of the raster's north edge.</summary>
        public double OriginLatitude { get; }
        public double PixelSizeLongitude { get; }
        public double PixelSizeLatitude { get; }
        public float? NoData { get; }

        private int TilesAcross => (Width + TileWidth - 1) / TileWidth;

        private CloudGeoTiff(HttpRangeReader reader, Uri uri, IReadOnlyDictionary<ushort, double[]> numeric, string? noData)
        {
            _reader = reader;
            Uri = uri;

            int Scalar(ushort tag, int? fallback = null) =>
                numeric.TryGetValue(tag, out var v) && v.Length > 0 ? (int)v[0]
                : fallback ?? throw new InvalidDataException($"GeoTIFF {uri} is missing required tag {tag}.");

            Width = Scalar(TagImageWidth);
            Height = Scalar(TagImageLength);
            BitsPerSample = Scalar(TagBitsPerSample, 1);
            Compression = Scalar(TagCompression, TileDecoder.CompressionNone);
            Predictor = Scalar(TagPredictor, TileDecoder.PredictorNone);
            SampleFormat = Scalar(TagSampleFormat, TileDecoder.SampleFormatUInt);

            if (Scalar(TagSamplesPerPixel, 1) != 1)
                throw new NotSupportedException("Only single-band GeoTIFFs are supported.");
            if (Scalar(TagPlanarConfiguration, 1) != 1)
                throw new NotSupportedException("Only chunky (contiguous) planar configuration is supported.");
            if (!numeric.ContainsKey(TagTileWidth))
                throw new NotSupportedException("Only tiled GeoTIFFs are supported (Cloud-Optimized GeoTIFF).");
            TileDecoder.Validate(Compression, Predictor, SampleFormat, BitsPerSample);

            TileWidth = Scalar(TagTileWidth);
            TileHeight = Scalar(TagTileLength);
            _tileOffsets = numeric[TagTileOffsets].Select(v => (long)v).ToArray();
            _tileByteCounts = numeric[TagTileByteCounts].Select(v => (long)v).ToArray();

            if (!numeric.TryGetValue(TagModelPixelScale, out var scale) || scale.Length < 2 ||
                !numeric.TryGetValue(TagModelTiepoint, out var tie) || tie.Length < 6)
                throw new NotSupportedException("GeoTIFF must be georeferenced with ModelTiepoint and ModelPixelScale.");

            PixelSizeLongitude = scale[0];
            PixelSizeLatitude = scale[1];
            // Tiepoint maps raster (I, J) to model (X, Y): X = lon, Y = lat.
            OriginLongitude = tie[3] - tie[0] * PixelSizeLongitude;
            OriginLatitude = tie[4] + tie[1] * PixelSizeLatitude;

            if (noData is not null && float.TryParse(noData.Trim('\0', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out float nd))
                NoData = nd;
        }

        /// <summary>Reads the header of a remote GeoTIFF. Returns null if the file does not exist.</summary>
        public static async Task<CloudGeoTiff?> OpenAsync(HttpRangeReader reader, Uri uri, CancellationToken ct = default)
        {
            byte[]? head = await reader.ReadAsync(uri, 0, HeaderProbeBytes, ct).ConfigureAwait(false);
            if (head is null) return null;
            if (head.Length < 8 || head[0] != (byte)'I' || head[1] != (byte)'I')
                throw new NotSupportedException($"{uri} is not a little-endian TIFF.");
            ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(2));
            if (magic == 43) throw new NotSupportedException("BigTIFF is not supported.");
            if (magic != 42) throw new InvalidDataException($"{uri} is not a TIFF file.");

            async Task<byte[]> Bytes(long offset, int length)
            {
                if (offset + length <= head.Length)
                    return head.AsSpan((int)offset, length).ToArray();
                byte[]? data = await reader.ReadAsync(uri, offset, length, ct).ConfigureAwait(false);
                if (data is null || data.Length < length)
                    throw new InvalidDataException($"{uri}: header data at {offset} is truncated.");
                return data;
            }

            long ifdOffset = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            byte[] countBytes = await Bytes(ifdOffset, 2).ConfigureAwait(false);
            int entryCount = BinaryPrimitives.ReadUInt16LittleEndian(countBytes);
            byte[] entries = await Bytes(ifdOffset + 2, entryCount * 12).ConfigureAwait(false);

            var numeric = new Dictionary<ushort, double[]>();
            string? noData = null;

            for (int i = 0; i < entryCount; i++)
            {
                ReadOnlyMemory<byte> entry = entries.AsMemory(i * 12, 12);
                ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(entry.Span);
                ushort type = BinaryPrimitives.ReadUInt16LittleEndian(entry.Span.Slice(2));
                int count = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(entry.Span.Slice(4)));

                int typeSize = type switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 or 11 => 4, 5 or 10 or 12 or 16 => 8, _ => 0 };
                if (typeSize == 0) continue;
                int size = typeSize * count;

                byte[] value = size <= 4
                    ? entry.Slice(8, size).ToArray()
                    : await Bytes(BinaryPrimitives.ReadUInt32LittleEndian(entry.Span.Slice(8)), size).ConfigureAwait(false);

                if (tag == TagGdalNoData && type == 2)
                    noData = Encoding.ASCII.GetString(value);
                else if (type != 2)
                    numeric[tag] = ParseNumbers(value, type, count);
            }

            return new CloudGeoTiff(reader, uri, numeric, noData);
        }

        private static double[] ParseNumbers(byte[] data, ushort type, int count)
        {
            var values = new double[count];
            var span = data.AsSpan();
            for (int i = 0; i < count; i++)
            {
                values[i] = type switch
                {
                    1 or 7 => span[i],
                    6 => (sbyte)span[i],
                    3 => BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(i * 2)),
                    8 => BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2)),
                    4 => BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 4)),
                    9 => BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 4)),
                    11 => BinaryPrimitives.ReadSingleLittleEndian(span.Slice(i * 4)),
                    12 => BinaryPrimitives.ReadDoubleLittleEndian(span.Slice(i * 8)),
                    16 => BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(i * 8)),
                    5 => (double)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 8)) / BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(i * 8 + 4)),
                    10 => (double)BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 8)) / BinaryPrimitives.ReadInt32LittleEndian(span.Slice(i * 8 + 4)),
                    _ => double.NaN,
                };
            }
            return values;
        }

        /// <summary>
        /// Samples the raster at each point. Points outside the raster, or on NoData pixels, give NaN.
        /// Downloads (and keeps in memory) only the tiles the points touch.
        /// </summary>
        public async Task<float[]> SampleAsync(IReadOnlyList<GeoPoint> points, RasterSampling sampling, CancellationToken ct = default)
        {
            var needed = new HashSet<int>();
            foreach (var p in points)
                foreach (var (col, row) in PixelsFor(p, sampling))
                    needed.Add(TileIndex(col, row));

            await Task.WhenAll(needed.Select(t => GetTileAsync(t, ct))).ConfigureAwait(false);

            var result = new float[points.Count];
            for (int i = 0; i < points.Count; i++)
                result[i] = SampleLoaded(points[i], sampling);
            return result;
        }

        private IEnumerable<(int Col, int Row)> PixelsFor(GeoPoint p, RasterSampling sampling)
        {
            var (px, py) = ToPixel(p);
            if (px < 0 || py < 0 || px >= Width || py >= Height) yield break;

            yield return ((int)px, (int)py);
            if (sampling == RasterSampling.Bilinear)
            {
                var (x0, y0, x1, y1, _, _) = BilinearCorners(px, py);
                yield return (x0, y0);
                yield return (x1, y0);
                yield return (x0, y1);
                yield return (x1, y1);
            }
        }

        private float SampleLoaded(GeoPoint p, RasterSampling sampling)
        {
            var (px, py) = ToPixel(p);
            if (px < 0 || py < 0 || px >= Width || py >= Height) return float.NaN;

            float nearest = PixelValue((int)px, (int)py);
            if (sampling == RasterSampling.Nearest) return nearest;

            var (x0, y0, x1, y1, tx, ty) = BilinearCorners(px, py);
            float v00 = PixelValue(x0, y0), v10 = PixelValue(x1, y0);
            float v01 = PixelValue(x0, y1), v11 = PixelValue(x1, y1);
            if (float.IsNaN(v00) || float.IsNaN(v10) || float.IsNaN(v01) || float.IsNaN(v11))
                return nearest;

            double top = v00 + (v10 - v00) * tx;
            double bottom = v01 + (v11 - v01) * tx;
            return (float)(top + (bottom - top) * ty);
        }

        private (double Px, double Py) ToPixel(GeoPoint p) =>
            ((p.Longitude - OriginLongitude) / PixelSizeLongitude,
             (OriginLatitude - p.Latitude) / PixelSizeLatitude);

        /// <summary>Surrounding pixel centres, clamped to the raster edge, plus interpolation weights.</summary>
        private (int X0, int Y0, int X1, int Y1, double Tx, double Ty) BilinearCorners(double px, double py)
        {
            double fx = px - 0.5, fy = py - 0.5;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            double tx = fx - x0, ty = fy - y0;
            int cx0 = Math.Clamp(x0, 0, Width - 1), cx1 = Math.Clamp(x0 + 1, 0, Width - 1);
            int cy0 = Math.Clamp(y0, 0, Height - 1), cy1 = Math.Clamp(y0 + 1, 0, Height - 1);
            return (cx0, cy0, cx1, cy1, tx, ty);
        }

        private int TileIndex(int col, int row) => (row / TileHeight) * TilesAcross + col / TileWidth;

        private float PixelValue(int col, int row)
        {
            int tileIndex = TileIndex(col, row);
            float[]? tile = _tiles[tileIndex].Value.Result; // loaded by SampleAsync before this is called
            if (tile is null) return float.NaN;

            float v = tile[(row % TileHeight) * TileWidth + col % TileWidth];
            return NoData.HasValue && v == NoData.Value ? float.NaN : v;
        }

        private Task<float[]?> GetTileAsync(int tileIndex, CancellationToken ct) =>
            _tiles.GetOrAdd(tileIndex, i => new Lazy<Task<float[]?>>(() => LoadTileAsync(i, ct))).Value;

        private async Task<float[]?> LoadTileAsync(int tileIndex, CancellationToken ct)
        {
            if (tileIndex >= _tileOffsets.Length || _tileByteCounts[tileIndex] == 0)
                return null; // sparse tile: no data stored

            await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                byte[]? data = await _reader.ReadAsync(Uri, _tileOffsets[tileIndex], checked((int)_tileByteCounts[tileIndex]), ct).ConfigureAwait(false);
                if (data is null) return null;
                return TileDecoder.Decode(data, TileWidth, TileHeight, Compression, Predictor, SampleFormat, BitsPerSample);
            }
            catch
            {
                // Do not cache failures (e.g. a cancelled or dropped download): let the next call retry.
                _tiles.TryRemove(tileIndex, out _);
                throw;
            }
            finally
            {
                _downloadGate.Release();
            }
        }
    }
}

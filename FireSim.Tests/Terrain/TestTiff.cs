using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace FireSim.Tests.Terrain
{
    /// <summary>
    /// Writes small tiled, Deflate-compressed, georeferenced GeoTIFFs in memory, in the same layout
    /// as the public COG rasters (uint8 without predictor, or float32 with the floating-point predictor).
    /// </summary>
    internal static class TestTiff
    {
        public static byte[] Build(int width, int height, int tileSize, Func<int, int, float> pixel, bool asFloat,
            double originLon, double originLat, double pixelSize, string? noData = null)
        {
            int tilesAcross = (width + tileSize - 1) / tileSize;
            int tilesDown = (height + tileSize - 1) / tileSize;
            int bytesPerSample = asFloat ? 4 : 1;

            var tiles = new List<byte[]>();
            for (int ty = 0; ty < tilesDown; ty++)
                for (int tx = 0; tx < tilesAcross; tx++)
                {
                    var raw = new byte[tileSize * tileSize * bytesPerSample];
                    for (int r = 0; r < tileSize; r++)
                    {
                        var row = raw.AsSpan(r * tileSize * bytesPerSample, tileSize * bytesPerSample);
                        for (int c = 0; c < tileSize; c++)
                        {
                            int col = tx * tileSize + c, rr = ty * tileSize + r;
                            float v = col < width && rr < height ? pixel(col, rr) : 0;
                            if (!asFloat) { row[c] = (byte)v; continue; }
                            uint bits = BitConverter.SingleToUInt32Bits(v);
                            for (int b = 0; b < 4; b++)
                                row[b * tileSize + c] = (byte)(bits >> (8 * (3 - b))); // MSB plane first
                        }
                        if (asFloat)
                            for (int i = row.Length - 1; i > 0; i--)
                                row[i] = (byte)(row[i] - row[i - 1]);
                    }
                    tiles.Add(Deflate(raw));
                }

            var entries = new List<(ushort Tag, ushort Type, int Count, byte[] Data)>
            {
                (256, 3, 1, U16(width)),
                (257, 3, 1, U16(height)),
                (258, 3, 1, U16(asFloat ? 32 : 8)),
                (259, 3, 1, U16(8)),
                (277, 3, 1, U16(1)),
                (284, 3, 1, U16(1)),
                (317, 3, 1, U16(asFloat ? 3 : 1)),
                (322, 3, 1, U16(tileSize)),
                (323, 3, 1, U16(tileSize)),
                (324, 4, tiles.Count, new byte[4 * tiles.Count]), // patched below
                (325, 4, tiles.Count, U32s(tiles.Select(t => (uint)t.Length))),
                (339, 3, 1, U16(asFloat ? 3 : 1)),
                (33550, 12, 3, F64s(pixelSize, pixelSize, 0)),
                (33922, 12, 6, F64s(0, 0, 0, originLon, originLat, 0)),
            };
            if (noData is not null)
                entries.Add((42113, 2, noData.Length + 1, Encoding.ASCII.GetBytes(noData + "\0")));

            int ifdOffset = 8;
            int ifdSize = 2 + entries.Count * 12 + 4;
            int extraOffset = ifdOffset + ifdSize;
            var extra = new List<byte>();
            var offsets = new Dictionary<ushort, int>();
            foreach (var e in entries.Where(e => e.Data.Length > 4))
            {
                offsets[e.Tag] = extraOffset + extra.Count;
                extra.AddRange(e.Data);
            }
            int dataOffset = extraOffset + extra.Count;

            var tileOffsets = new uint[tiles.Count];
            int pos = dataOffset;
            for (int i = 0; i < tiles.Count; i++) { tileOffsets[i] = (uint)pos; pos += tiles[i].Length; }
            byte[] tileOffsetBytes = U32s(tileOffsets);
            int tileOffsetsTagPos = offsets.TryGetValue(324, out int p) ? p - extraOffset : -1;
            if (tileOffsetsTagPos >= 0)
                for (int i = 0; i < tileOffsetBytes.Length; i++) extra[tileOffsetsTagPos + i] = tileOffsetBytes[i];

            var file = new byte[pos];
            file[0] = (byte)'I'; file[1] = (byte)'I';
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)ifdOffset);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(ifdOffset), (ushort)entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                var (tag, type, count, data) = entries[i];
                var slot = file.AsSpan(ifdOffset + 2 + i * 12, 12);
                BinaryPrimitives.WriteUInt16LittleEndian(slot, tag);
                BinaryPrimitives.WriteUInt16LittleEndian(slot.Slice(2), type);
                BinaryPrimitives.WriteUInt32LittleEndian(slot.Slice(4), (uint)count);
                if (data.Length > 4) BinaryPrimitives.WriteUInt32LittleEndian(slot.Slice(8), (uint)offsets[tag]);
                else if (tag == 324) tileOffsetBytes.CopyTo(slot.Slice(8));
                else data.CopyTo(slot.Slice(8));
            }
            extra.ToArray().CopyTo(file, extraOffset);
            pos = dataOffset;
            foreach (var t in tiles) { t.CopyTo(file, pos); pos += t.Length; }
            return file;
        }

        private static byte[] Deflate(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);
            return ms.ToArray();
        }

        private static byte[] U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); return b; }
        private static byte[] U32s(IEnumerable<uint> vs) => vs.SelectMany(v => { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); return b; }).ToArray();
        private static byte[] F64s(params double[] vs) => vs.SelectMany(v => { var b = new byte[8]; BinaryPrimitives.WriteDoubleLittleEndian(b, v); return b; }).ToArray();
    }

    /// <summary>Serves in-memory files by URL with HTTP Range support; unknown URLs answer 403 like S3.</summary>
    internal sealed class FakeRangeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files;
        public int RequestCount { get; private set; }

        public FakeRangeHandler(Dictionary<string, byte[]> files) => _files = files;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestCount++;
            if (!_files.TryGetValue(request.RequestUri!.AbsoluteUri, out var data))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));

            var range = request.Headers.Range!.Ranges.Single();
            long from = range.From!.Value;
            long to = Math.Min(range.To!.Value, data.Length - 1);
            var slice = data.AsSpan((int)from, (int)(to - from + 1)).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(slice) });
        }
    }
}

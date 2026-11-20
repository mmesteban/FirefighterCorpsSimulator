using System.Buffers.Binary;
using System.IO.Compression;

namespace FireSim.Terrain.GeoTiff
{
    /// <summary>
    /// Decodes one compressed TIFF tile into float samples. Supports what the public COG rasters use:
    /// no compression or Deflate; predictor none, horizontal (8/16-bit) or floating point; and
    /// uint8, int16, uint16 and float32 samples. Single band, little-endian, chunky layout only.
    /// </summary>
    internal static class TileDecoder
    {
        public const int CompressionNone = 1;
        public const int CompressionDeflate = 8;
        public const int CompressionDeflateLegacy = 32946;

        public const int PredictorNone = 1;
        public const int PredictorHorizontal = 2;
        public const int PredictorFloatingPoint = 3;

        public const int SampleFormatUInt = 1;
        public const int SampleFormatInt = 2;
        public const int SampleFormatFloat = 3;

        public static void Validate(int compression, int predictor, int sampleFormat, int bitsPerSample)
        {
            if (compression is not (CompressionNone or CompressionDeflate or CompressionDeflateLegacy))
                throw new NotSupportedException($"TIFF compression {compression} is not supported.");
            if (predictor is not (PredictorNone or PredictorHorizontal or PredictorFloatingPoint))
                throw new NotSupportedException($"TIFF predictor {predictor} is not supported.");
            bool ok = (sampleFormat, bitsPerSample) is (SampleFormatUInt, 8) or (SampleFormatUInt, 16)
                or (SampleFormatInt, 16) or (SampleFormatFloat, 32);
            if (!ok)
                throw new NotSupportedException($"TIFF sample format {sampleFormat} with {bitsPerSample} bits is not supported.");
            if (predictor == PredictorFloatingPoint && sampleFormat != SampleFormatFloat)
                throw new NotSupportedException("Floating-point predictor requires float samples.");
            if (predictor == PredictorHorizontal && sampleFormat == SampleFormatFloat)
                throw new NotSupportedException("Horizontal predictor on float samples is not supported.");
        }

        public static float[] Decode(byte[] compressed, int tileWidth, int tileHeight,
            int compression, int predictor, int sampleFormat, int bitsPerSample)
        {
            int bytesPerSample = bitsPerSample / 8;
            int rowBytes = tileWidth * bytesPerSample;
            byte[] raw = Decompress(compressed, compression, rowBytes * tileHeight);

            var samples = new float[tileWidth * tileHeight];
            for (int row = 0; row < tileHeight; row++)
            {
                Span<byte> rowSpan = raw.AsSpan(row * rowBytes, rowBytes);
                Span<float> outRow = samples.AsSpan(row * tileWidth, tileWidth);

                if (predictor == PredictorFloatingPoint)
                    DecodeFloatingPointRow(rowSpan, outRow, tileWidth, bytesPerSample);
                else
                {
                    if (predictor == PredictorHorizontal)
                        UndoHorizontalDifferencing(rowSpan, tileWidth, bytesPerSample);
                    ConvertRow(rowSpan, outRow, sampleFormat, bytesPerSample);
                }
            }
            return samples;
        }

        private static byte[] Decompress(byte[] data, int compression, int expectedLength)
        {
            byte[] output = new byte[expectedLength];
            if (compression == CompressionNone)
            {
                Buffer.BlockCopy(data, 0, output, 0, Math.Min(data.Length, expectedLength));
                return output;
            }

            // TIFF "Deflate" is a zlib stream (2-byte header + Adler-32 trailer).
            using var input = new MemoryStream(data);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            int total = 0;
            while (total < expectedLength)
            {
                int read = zlib.Read(output, total, expectedLength - total);
                if (read == 0) break;
                total += read;
            }
            if (total < expectedLength)
                throw new InvalidDataException($"Tile decompressed to {total} bytes, expected {expectedLength}.");
            return output;
        }

        /// <summary>
        /// Floating-point predictor (Adobe TIFF Technote 3): each row stores the samples' bytes as
        /// planes, most significant byte first, then byte-wise horizontal differencing over the row.
        /// </summary>
        internal static void DecodeFloatingPointRow(Span<byte> row, Span<float> output, int width, int bytesPerSample)
        {
            for (int i = 1; i < row.Length; i++)
                row[i] = (byte)(row[i] + row[i - 1]);

            for (int i = 0; i < width; i++)
            {
                uint bits = 0;
                for (int b = 0; b < bytesPerSample; b++)
                    bits = (bits << 8) | row[b * width + i];
                output[i] = BitConverter.UInt32BitsToSingle(bits);
            }
        }

        private static void UndoHorizontalDifferencing(Span<byte> row, int width, int bytesPerSample)
        {
            if (bytesPerSample == 1)
            {
                for (int i = 1; i < width; i++)
                    row[i] = (byte)(row[i] + row[i - 1]);
                return;
            }

            ushort previous = BinaryPrimitives.ReadUInt16LittleEndian(row);
            for (int i = 1; i < width; i++)
            {
                Span<byte> slot = row.Slice(i * 2, 2);
                previous = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(slot) + previous);
                BinaryPrimitives.WriteUInt16LittleEndian(slot, previous);
            }
        }

        private static void ConvertRow(ReadOnlySpan<byte> row, Span<float> output, int sampleFormat, int bytesPerSample)
        {
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = (sampleFormat, bytesPerSample) switch
                {
                    (SampleFormatUInt, 1) => row[i],
                    (SampleFormatUInt, 2) => BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(i * 2)),
                    (SampleFormatInt, 2) => BinaryPrimitives.ReadInt16LittleEndian(row.Slice(i * 2)),
                    _ => BinaryPrimitives.ReadSingleLittleEndian(row.Slice(i * 4)),
                };
            }
        }
    }
}

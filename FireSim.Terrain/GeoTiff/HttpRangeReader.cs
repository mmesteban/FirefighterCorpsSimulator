using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace FireSim.Terrain.GeoTiff
{
    /// <summary>
    /// Reads byte ranges of remote files with HTTP Range requests, optionally caching each range on disk.
    /// Remote rasters are immutable releases, so cached ranges never need invalidating.
    /// </summary>
    public sealed class HttpRangeReader
    {
        private readonly HttpClient _http;
        private readonly string? _cacheDirectory;

        /// <param name="http">Client owned by the caller.</param>
        /// <param name="cacheDirectory">Folder for cached ranges, or null to disable the disk cache.</param>
        public HttpRangeReader(HttpClient http, string? cacheDirectory = null)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _cacheDirectory = cacheDirectory;
        }

        /// <summary>
        /// Returns the bytes [offset, offset + length), or null if the file does not exist (HTTP 403/404).
        /// The result can be shorter than <paramref name="length"/> when the range runs past the end of the file.
        /// </summary>
        public async Task<byte[]?> ReadAsync(Uri uri, long offset, int length, CancellationToken ct = default)
        {
            string? cachePath = GetCachePath(uri, offset, length);
            if (cachePath is not null && File.Exists(cachePath))
                return await File.ReadAllBytesAsync(cachePath, ct).ConfigureAwait(false);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            // S3 public buckets answer 403 (not 404) for keys that do not exist, e.g. ocean-only DEM tiles.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                return null;
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                return Array.Empty<byte>();
            response.EnsureSuccessStatusCode();

            byte[] data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                // Server ignored the Range header and sent the whole file: cut out the requested slice.
                int available = (int)Math.Clamp(data.LongLength - offset, 0, length);
                data = data.AsSpan((int)Math.Min(offset, data.LongLength), available).ToArray();
            }

            if (cachePath is not null)
                await WriteCacheAsync(cachePath, data, ct).ConfigureAwait(false);
            return data;
        }

        private string? GetCachePath(Uri uri, long offset, int length)
        {
            if (_cacheDirectory is null) return null;
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri));
            string folder = Convert.ToHexString(hash, 0, 12).ToLowerInvariant();
            return Path.Combine(_cacheDirectory, folder, $"{offset}_{length}.bin");
        }

        private static async Task WriteCacheAsync(string path, byte[] data, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temp, data, ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
    }
}

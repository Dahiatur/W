using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace EdgeWidgets.Core.Updates;

/// <summary>
/// Downloads a release installer and checks it before anything runs: the address must be an
/// https GitHub download of this repository, and the file's SHA-256 must equal the digest GitHub
/// published for the asset. A file that fails a check is deleted.
/// </summary>
public sealed class UpdateDownloader
{
    private readonly HttpClient _http;

    public UpdateDownloader(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    /// <summary>True for https://github.com/{Repository}/releases/download/... addresses only.</summary>
    public static bool IsTrustedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        u.AbsolutePath.StartsWith($"/{UpdateChecker.Repository}/releases/download/", StringComparison.OrdinalIgnoreCase);

    public static string Sha256Of(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Downloads into <paramref name="folder"/> and returns the checked file's path. Throws with a readable message on failure.</summary>
    public async Task<string> DownloadAsync(ReleaseInstaller installer, string folder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!IsTrustedUrl(installer.Url)) throw new InvalidOperationException("The download address isn't an EdgeWidgets release on GitHub.");
        if (string.IsNullOrEmpty(installer.Sha256)) throw new InvalidOperationException("The release has no checksum, so it can't be verified.");
        if (installer.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new InvalidOperationException("Unexpected installer name.");

        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, installer.Name);
        using (var req = new HttpRequestMessage(HttpMethod.Get, installer.Url))
        {
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("EdgeWidgets", "1"));
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            long? total = resp.Content.Headers.ContentLength;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report((double)done / total.Value);
            }
        }

        string actual = Sha256Of(path);
        if (!actual.Equals(installer.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(path); } catch (IOException) { }
            throw new InvalidOperationException("The downloaded file doesn't match the release's checksum, so it was deleted.");
        }
        return path;
    }
}

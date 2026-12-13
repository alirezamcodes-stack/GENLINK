using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Warfynx;

record ReleaseInfo(
    string Tag,
    Version Version,
    string Name,
    string Notes,
    string PageUrl,
    string InstallerUrl,
    long InstallerSize,
    string Sha256Url,
    DateTimeOffset? PublishedAt);

record UpdateCheckResult(bool UpdateAvailable, ReleaseInfo? Release, string? Error = null);
record DownloadProgress(long BytesDone, long BytesTotal, int Percent, string StageEn, string StageFa);
record RepoInfo(string FullName, string Description, string LicenseSpdx, string LicenseName, int Stars, string Homepage, DateTimeOffset? UpdatedAt);

static class Updater
{
    public const string RepoOwner = "alirezamcodes-stack";
    public const string RepoName = "GENLINK";
    public const string RepoUrl = $"https://github.com/{RepoOwner}/{RepoName}";
    public const string WebsiteUrl = $"https://{RepoOwner}.github.io/{RepoName}/";
    public const string IssuesUrl = $"{RepoUrl}/issues";
    public const string LicenseUrl = $"{RepoUrl}/blob/main/LICENSE";
    public const string ApiRepoUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}";
    public const string ApiLatestUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    static readonly string[] TrustedHosts = [
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    ];

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? new Version(0, 5, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string CurrentVersionText => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var dash = s.IndexOfAny(['-', '+']);
        if (dash >= 0) s = s[..dash];
        var m = Regex.Match(s, @"^(\d+)\.(\d+)(?:\.(\d+))?$");
        if (!m.Success) return false;
        int maj = int.Parse(m.Groups[1].Value);
        int min = int.Parse(m.Groups[2].Value);
        int pat = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        version = new Version(maj, min, pat);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current) => candidate > current;

    static readonly string[] TrustedWebHosts = [
        "github.com",
        $"{RepoOwner}.github.io"
    ];

    public static bool IsTrustedWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var h in TrustedWebHosts)
            if (string.Equals(uri.Host, h, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static bool IsTrustedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var h in TrustedHosts)
        {
            if (string.Equals(uri.Host, h, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static string? ParseSha256Sums(string content, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var m = Regex.Match(line, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (!m.Success) continue;
            var file = Path.GetFileName(m.Groups[2].Value.Trim());
            if (string.Equals(file, targetFileName, StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    static HttpClient CreateHttp(TimeSpan timeout)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };
        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"GENLINK/{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = CreateHttp(TimeSpan.FromSeconds(12));
            using var resp = await http.GetAsync(ApiLatestUrl, ct);
            if ((int)resp.StatusCode == 404)
                return new UpdateCheckResult(false, null, null); // No releases published yet
            if (!resp.IsSuccessStatusCode)
                return new UpdateCheckResult(false, null, $"GitHub API HTTP {(int)resp.StatusCode}");

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            if (root.TryGetProperty("draft", out var d) && d.GetBoolean())
                return new UpdateCheckResult(false, null);
            if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
                return new UpdateCheckResult(false, null);

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!TryParseVersion(tag, out var ver))
                return new UpdateCheckResult(false, null, "Invalid release version tag");

            var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? tag : tag;
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var pageUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? RepoUrl : RepoUrl;
            DateTimeOffset? published = null;
            if (root.TryGetProperty("published_at", out var pub) && DateTimeOffset.TryParse(pub.GetString(), out var dt))
                published = dt;

            string installerUrl = "", shaUrl = "";
            long installerSize = 0;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var aname = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                    var dl = a.TryGetProperty("browser_download_url", out var du) ? du.GetString() ?? "" : "";
                    var sz = a.TryGetProperty("size", out var asz) ? asz.GetInt64() : 0;
                    if (!IsTrustedDownloadUrl(dl)) continue;

                    if (aname.Equals("GENLINK-Setup.exe", StringComparison.OrdinalIgnoreCase) ||
                        (installerUrl == "" && aname.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && aname.Contains("Setup", StringComparison.OrdinalIgnoreCase)))
                    {
                        installerUrl = dl;
                        installerSize = sz;
                    }
                    else if (aname.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
                             aname.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                    {
                        shaUrl = dl;
                    }
                }
            }

            if (installerUrl == "")
                return new UpdateCheckResult(false, null, "Release has no Windows installer asset");
            if (shaUrl == "")
                return new UpdateCheckResult(false, null, "Release is missing required SHA256SUMS.txt");

            var safePage = IsTrustedWebUrl(pageUrl) ? pageUrl : RepoUrl;
            var info = new ReleaseInfo(tag, ver, name, notes, safePage, installerUrl, installerSize, shaUrl, published);
            return new UpdateCheckResult(IsNewer(ver, CurrentVersion), info);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, null, ex.Message);
        }
    }

    public static async Task<RepoInfo?> FetchRepoInfoAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = CreateHttp(TimeSpan.FromSeconds(8));
            using var resp = await http.GetAsync(ApiRepoUrl, ct);
            if (!resp.IsSuccessStatusCode) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var r = doc.RootElement;
            var full = r.TryGetProperty("full_name", out var fn) ? fn.GetString() ?? $"{RepoOwner}/{RepoName}" : $"{RepoOwner}/{RepoName}";
            var desc = r.TryGetProperty("description", out var ds) ? ds.GetString() ?? "" : "";
            var stars = r.TryGetProperty("stargazers_count", out var st) ? st.GetInt32() : 0;
            var home = r.TryGetProperty("homepage", out var hp) && IsTrustedWebUrl(hp.GetString()) ? hp.GetString()! : WebsiteUrl;
            string spdx = "MIT", licName = "MIT License";
            if (r.TryGetProperty("license", out var lic) && lic.ValueKind == JsonValueKind.Object)
            {
                if (lic.TryGetProperty("spdx_id", out var sp) && !string.IsNullOrWhiteSpace(sp.GetString())) spdx = sp.GetString()!;
                if (lic.TryGetProperty("name", out var ln) && !string.IsNullOrWhiteSpace(ln.GetString())) licName = ln.GetString()!;
            }
            DateTimeOffset? updated = null;
            if (r.TryGetProperty("pushed_at", out var pu) && DateTimeOffset.TryParse(pu.GetString(), out var dt)) updated = dt;
            return new RepoInfo(full, desc, spdx, licName, stars, home, updated);
        }
        catch { return null; }
    }

    public static async Task<string> DownloadAndVerifyAsync(ReleaseInfo release, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (!IsTrustedDownloadUrl(release.InstallerUrl))
            throw new InvalidOperationException("Untrusted download URL.");

        var updateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GENLINK", "updates");
        Directory.CreateDirectory(updateDir);

        // Clean older staged installers
        try
        {
            foreach (var old in Directory.EnumerateFiles(updateDir, "GENLINK-Setup-*.exe*"))
                File.Delete(old);
        }
        catch { }

        string? expectedHash = null;
        using var http = CreateHttp(TimeSpan.FromMinutes(10));

        if (string.IsNullOrEmpty(release.Sha256Url) || !IsTrustedDownloadUrl(release.Sha256Url))
            throw new InvalidOperationException("Release is missing a trusted SHA256SUMS.txt checksum.");

        progress?.Report(new DownloadProgress(0, release.InstallerSize, 2, "Fetching SHA-256 checksum…", "دریافت امضای SHA-256 فایل…"));
        using (var shaResp = await http.GetAsync(release.Sha256Url, ct))
        {
            shaResp.EnsureSuccessStatusCode();
            if (shaResp.RequestMessage?.RequestUri != null && !IsTrustedDownloadUrl(shaResp.RequestMessage.RequestUri.ToString()))
                throw new InvalidOperationException("Checksum redirected to untrusted host.");
            var sums = await shaResp.Content.ReadAsStringAsync(ct);
            expectedHash = ParseSha256Sums(sums, "GENLINK-Setup.exe")
                ?? throw new InvalidDataException("SHA256SUMS.txt does not contain an entry for GENLINK-Setup.exe.");
        }

        var safeTag = Regex.Replace(release.Tag, @"[^0-9A-Za-z._-]", "");
        var finalPath = Path.Combine(updateDir, $"GENLINK-Setup-{safeTag}.exe");
        var partPath = finalPath + ".part";

        try
        {
            using (var resp = await http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                if (resp.RequestMessage?.RequestUri != null && !IsTrustedDownloadUrl(resp.RequestMessage.RequestUri.ToString()))
                    throw new InvalidOperationException("Redirected to untrusted download host.");

                var total = resp.Content.Headers.ContentLength ?? release.InstallerSize;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                var buf = new byte[65536];
                long done = 0;
                var sw = Stopwatch.StartNew();
                long lastReportMs = -200;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    sha.AppendData(buf, 0, n);
                    done += n;
                    if (sw.ElapsedMilliseconds - lastReportMs >= 120 || done == total)
                    {
                        lastReportMs = sw.ElapsedMilliseconds;
                        int pct = total > 0 ? (int)Math.Clamp(done * 95 / total, 3, 95) : 50;
                        var mbDone = done / (1024.0 * 1024.0);
                        var mbTot = total > 0 ? total / (1024.0 * 1024.0) : 0;
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        var en = total > 0
                            ? string.Format(inv, "Downloading update… {0:0.0} / {1:0.0} MB", mbDone, mbTot)
                            : string.Format(inv, "Downloading update… {0:0.0} MB", mbDone);
                        var fa = total > 0
                            ? string.Format(inv, "در حال دانلود آپدیت… {0:0.0} از {1:0.0} مگابایت", mbDone, mbTot)
                            : string.Format(inv, "در حال دانلود آپدیت… {0:0.0} مگابایت", mbDone);
                        progress?.Report(new DownloadProgress(done, total, pct, en, fa));
                    }
                }
                await dst.FlushAsync(ct);

                progress?.Report(new DownloadProgress(done, total, 98, "Verifying installer integrity (SHA-256)…", "در حال بررسی اصالت فایل (SHA-256)…"));
                var actualHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (expectedHash != null && !string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SHA-256 verification failed! Expected {expectedHash[..12]}…, got {actualHash[..12]}….");
            }

            // Verify valid Windows PE executable header ("MZ") and reasonable size
            var fi = new FileInfo(partPath);
            if (fi.Length < 1024 * 1024)
                throw new InvalidDataException("Downloaded update file is incomplete.");
            var hdr = new byte[2];
            using (var fs = File.OpenRead(partPath)) _ = fs.Read(hdr, 0, 2);
            if (hdr[0] != 0x4D || hdr[1] != 0x5A)
                throw new InvalidDataException("Downloaded file is not a valid Windows installer.");

            File.Move(partPath, finalPath, true);
            progress?.Report(new DownloadProgress(fi.Length, fi.Length, 100, "Verified — launching installer…", "تأیید شد — در حال اجرای نصاب…"));
            return finalPath;
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            throw;
        }
    }

    public static void LaunchInstaller(string installerPath)
    {
        Process.Start(new ProcessStartInfo(installerPath)
        {
            Arguments = "/SP- /SILENT /CLOSEAPPLICATIONS /NORESTART /RELAUNCH",
            UseShellExecute = true,
            Verb = "runas"
        });
    }
}

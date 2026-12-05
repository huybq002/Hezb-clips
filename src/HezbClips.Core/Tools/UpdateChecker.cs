using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using HezbClips.Core.Localization;
using HezbClips.Core.Settings;

namespace HezbClips.Core.Tools;

/// <summary>What the update feed says: {"version":"1.2.0","url":"https://…","notes":"…","sha256":"optional"}.</summary>
public record UpdateInfo(string Version, string Url, string Notes, string? Sha256);

/// <summary>A check failed in a way the user can understand (offline, rate limited, bad answer). The message is localized.</summary>
public class UpdateCheckException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>When to check and which versions to ignore; pure functions so they can be tested without a clock.</summary>
public static class UpdatePolicy
{
    public static readonly TimeSpan AutoInterval = TimeSpan.FromHours(24);
    /// <summary>Opening Settings re-checks when the last check is older than this.</summary>
    public static readonly TimeSpan SettingsInterval = TimeSpan.FromHours(1);

    /// <summary>A silent check is due: switched on, not while recording, and the last check is at least `minAge` old (24 h at start, 1 h when Settings opens).</summary>
    public static bool ShouldAutoCheck(AppSettings s, DateTime utcNow, bool recording, TimeSpan? minAge = null) =>
        s.AutoCheckUpdates && !recording && (s.LastUpdateCheck > utcNow || utcNow - s.LastUpdateCheck >= (minAge ?? AutoInterval));
}

public class UpdateChecker(HttpClient http)
{
    public const string GitHubLatestUrl = "https://api.github.com/repos/huybq002/Hezb-clips/releases/latest";
    public const string UserAgent = "HezbClips-Updater";
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Hosts a GitHub release download may come from: the exact names, or any subdomain of them.</summary>
    public static readonly string[] AllowedDownloadHosts = ["github.com", "githubusercontent.com"];

    static readonly Regex InstallerName = new(@"^HezbClips-Setup-.+\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>An empty setting means the official GitHub releases of this project.</summary>
    public static string ResolveFeedUrl(string? configured) => string.IsNullOrWhiteSpace(configured) ? GitHubLatestUrl : configured.Trim();

    /// <summary>"1.0.10", "v1.0.1" and "V1.0.1" are accepted; anything else (including "1.0.1-beta") is null.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.Length > 1 && (t[0] == 'v' || t[0] == 'V')) t = t[1..];
        return Version.TryParse(t, out var v) ? v : null;
    }

    public static bool IsAllowedDownloadHost(Uri u, IEnumerable<string>? hosts = null)
    {
        if (u.Scheme != Uri.UriSchemeHttps) return false;
        var h = u.Host.ToLowerInvariant();
        return (hosts ?? AllowedDownloadHosts).Any(a => h == a || h.EndsWith("." + a));
    }

    static bool IsGitHubFeed(string feedUrl) =>
        feedUrl.TrimEnd('/').Equals(GitHubLatestUrl, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns the update when it is newer than `current`, otherwise null. Only https feeds are accepted.
    /// The GitHub releases API address (or an empty one) is read as a GitHub release; anything else as the JSON feed.</summary>
    public async Task<UpdateInfo?> CheckAsync(string? feedUrl, Version current, CancellationToken ct = default)
    {
        feedUrl = ResolveFeedUrl(feedUrl);
        if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException(Loc.T("Địa chỉ cập nhật phải bắt đầu bằng https://"), nameof(feedUrl));
        return IsGitHubFeed(feedUrl) ? await CheckGitHubAsync(u, current, ct) : await CheckJsonFeedAsync(u, current, ct);
    }

    /// <summary>The silent check: honours the throttle (`minAge`, 24 h by default) and the recording rule, stamps
    /// LastUpdateCheck after a "nothing new" answer, and swallows every failure (offline, rate limit, bad answer) as "nothing to report".</summary>
    public async Task<UpdateInfo?> AutoCheckAsync(AppSettings s, Version current, bool recording, DateTime utcNow, Action save, TimeSpan? minAge = null, CancellationToken ct = default)
    {
        if (!UpdatePolicy.ShouldAutoCheck(s, utcNow, recording, minAge)) return null;
        try
        {
            var info = await CheckAsync(s.UpdateFeedUrl, current, ct);
            // only a "nothing new" answer is remembered: while an update is waiting, every start and every Settings visit looks again, so the button comes back after a restart
            if (info is null) { s.LastUpdateCheck = utcNow; try { save(); } catch (Exception) { } }
            return info;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    async Task<UpdateInfo?> CheckJsonFeedAsync(Uri u, Version current, CancellationToken ct)
    {
        var json = await GetTextAsync(u, "application/json", ct);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var ver = r.GetProperty("version").GetString() ?? "";
            var url = r.GetProperty("url").GetString() ?? "";
            var latest = ParseVersion(ver) ?? throw new FormatException(Loc.T("Phiên bản trong feed không hợp lệ: ") + ver);
            if (!Uri.TryCreate(url, UriKind.Absolute, out var dl) || dl.Scheme != Uri.UriSchemeHttps)
                throw new FormatException(Loc.T("Link tải trong feed phải là https."));
            if (latest <= current) return null;
            return new UpdateInfo(ver, url,
                r.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "",
                r.TryGetProperty("sha256", out var h) ? h.GetString() : null);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException(Loc.T("Feed cập nhật không đọc được."), ex);
        }
    }

    async Task<UpdateInfo?> CheckGitHubAsync(Uri u, Version current, CancellationToken ct)
    {
        var json = await GetTextAsync(u, "application/vnd.github+json", ct);
        JsonElement root;
        try { root = JsonDocument.Parse(json).RootElement; }
        catch (JsonException ex) { throw new UpdateCheckException(Loc.T("Phản hồi từ GitHub không đọc được."), ex); }
        if (root.ValueKind != JsonValueKind.Object) throw new UpdateCheckException(Loc.T("Phản hồi từ GitHub không đọc được."));
        if (Flag(root, "draft") || Flag(root, "prerelease")) return null;
        var tag = Str(root, "tag_name");
        var latest = ParseVersion(tag) ?? throw new UpdateCheckException(Loc.T("Phiên bản trong feed không hợp lệ: ") + tag);
        if (latest <= current) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        JsonElement? setup = null; var all = new List<JsonElement>();
        foreach (var a in assets.EnumerateArray())
        {
            all.Add(a);
            if (setup is null && InstallerName.IsMatch(Str(a, "name"))) setup = a;
        }
        if (setup is not { } s) return null;
        var name = Str(s, "name");
        var url = Str(s, "browser_download_url");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var dl) || !IsAllowedDownloadHost(dl))
            throw new UpdateCheckException(Loc.T("Link tải không nằm trên GitHub, đã từ chối."));

        var sha = ParseDigest(Str(s, "digest"));
        if (sha is null)
        {
            // no digest on the asset: the sibling "<installer>.sha256" file carries it
            foreach (var a in all)
            {
                if (!Str(a, "name").Equals(name + ".sha256", StringComparison.OrdinalIgnoreCase)) continue;
                var shaUrl = Str(a, "browser_download_url");
                if (!Uri.TryCreate(shaUrl, UriKind.Absolute, out var su) || !IsAllowedDownloadHost(su)) break;
                sha = ParseDigest(await GetTextAsync(su, "text/plain", ct));
                break;
            }
        }
        return new UpdateInfo(tag.TrimStart('v', 'V'), url, Str(root, "body"), sha);
    }

    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static readonly Regex Hex64 = new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

    /// <summary>"sha256:abc…" (GitHub digest) or a *.sha256 file ("abc…  name.exe"): the first token, when it is 64 hex digits.</summary>
    public static string? ParseDigest(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) t = t[7..].TrimStart();
        var first = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return Hex64.IsMatch(first) ? first.ToLowerInvariant() : null;
    }

    /// <summary>GET with the generic updater headers and a 15 s limit; rate limits, HTTP errors and network problems become <see cref="UpdateCheckException"/>.</summary>
    async Task<string> GetTextAsync(Uri u, string accept, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CheckTimeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, u);
            req.Headers.TryAddWithoutValidation("Accept", accept);
            if (http.DefaultRequestHeaders.UserAgent.Count == 0) req.Headers.UserAgent.ParseAdd(UserAgent);
            using var resp = await http.SendAsync(req, cts.Token);
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateCheckException(Loc.T("GitHub đang giới hạn số lần kiểm tra. Hãy thử lại sau ít phút."));
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateCheckException(Loc.T("Không tìm thấy thông tin bản phát hành."));
            if (!resp.IsSuccessStatusCode)
                throw new UpdateCheckException(Loc.T("Máy chủ cập nhật trả về lỗi {0}.", (int)resp.StatusCode));
            return await resp.Content.ReadAsStringAsync(cts.Token);
        }
        catch (HttpRequestException ex) { throw new UpdateCheckException(Loc.T("Không kết nối được tới máy chủ cập nhật. Kiểm tra mạng rồi thử lại."), ex); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        { throw new UpdateCheckException(Loc.T("Máy chủ cập nhật không phản hồi kịp (quá 15 giây)."), ex); }
    }

    /// <summary>Download the update into destDir and verify its SHA-256. A file without a known SHA-256 is never downloaded.
    /// The bytes land in "*.part" first and only a verified file gets its real name, so an aborted download leaves nothing usable.</summary>
    public async Task<string> DownloadAsync(UpdateInfo info, string destDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (ParseDigest(info.Sha256) is not { } expected)
            throw new InvalidOperationException(Loc.T("Bản cập nhật không có mã SHA-256 nên sẽ không được cài đặt."));
        Directory.CreateDirectory(destDir);
        var name = Path.GetFileName(new Uri(info.Url).LocalPath);
        if (string.IsNullOrWhiteSpace(name)) name = $"HezbClips-{info.Version}.bin";
        var path = Path.Combine(destDir, name);
        var part = path + ".part";
        try
        {
            await new ToolInstaller(http).DownloadAsync(info.Url, part, progress, ct);
            string actual;
            await using (var fs = File.OpenRead(part)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.T("File tải về không khớp mã SHA-256, đã hủy để an toàn."));
            File.Move(part, path, overwrite: true);
            return path;
        }
        finally { try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>Remove installers left over from an earlier update (called at start; a file still in use is kept for next time).</summary>
    public static void CleanupDownloads(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir))
            try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HezbClips.Core.Translation;

/// <summary>A LibreTranslate server the user runs (or trusts): POST JSON to &lt;url&gt;/translate. Plain http is allowed only for
/// this machine or a private network; any other server needs https.</summary>
public sealed class LibreTranslateTranslator(HttpClient http, string baseUrl, string? apiKey = null) : ITranslator
{
    public const int MaxChars = 4000;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public string ServiceName => Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var u) ? u.Host : "LibreTranslate";

    /// <summary>Endpoint URL for a server address, or null when the address is unusable (not http/https, or http to a public host).</summary>
    public static Uri? EndpointFor(string baseUrl)
    {
        if (!Uri.TryCreate((baseUrl ?? "").Trim(), UriKind.Absolute, out var u)) return null;
        if (u.Scheme == Uri.UriSchemeHttp && !IsLocalOrPrivate(u.Host)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return null;
        var path = u.AbsolutePath.TrimEnd('/');
        return new UriBuilder(u) { Path = path + "/translate", Query = "", Fragment = "" }.Uri;
    }

    /// <summary>localhost, loopback, private ranges (10/8, 172.16/12, 192.168/16, link-local), IPv6 loopback / ULA, and single-label or .local / .lan names.</summary>
    public static bool IsLocalOrPrivate(string host)
    {
        host = host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(host, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 169 && b[1] == 254;
        }
        return !host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken ct = default)
    {
        var url = EndpointFor(baseUrl) ?? throw new TranslateException(TranslateError.Config, 0,
            HezbClips.Core.Localization.Loc.T("Địa chỉ máy chủ không hợp lệ. Dùng https, hoặc http chỉ cho máy này và mạng nội bộ."));
        if (string.IsNullOrWhiteSpace(text)) return "";
        var parts = new List<string>();
        foreach (var piece in TextSplitter.Split(text, MaxChars))
            parts.Add(await SendAsync(url, piece, targetLanguage, ct));
        return string.Join("\n", parts);
    }

    /// <summary>The JSON body: {"q","source":"auto","target","format":"text"} plus "api_key" only when a key is set.</summary>
    public static string BuildBody(string text, string target, string? key)
    {
        var o = new Dictionary<string, string> { ["q"] = text, ["source"] = "auto", ["target"] = target, ["format"] = "text" };
        if (!string.IsNullOrWhiteSpace(key)) o["api_key"] = key.Trim();
        return JsonSerializer.Serialize(o, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    async Task<string> SendAsync(Uri url, string piece, string target, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(BuildBody(piece, target, apiKey), Encoding.UTF8, "application/json") };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(Timeout);
        try
        {
            using var resp = await http.SendAsync(req, cts.Token);
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            if (!resp.IsSuccessStatusCode) throw TranslateException.FromStatus((int)resp.StatusCode, ErrorText(body));
            try
            {
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.GetProperty("translatedText").GetString() ?? "";
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { throw TranslateException.Invalid(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw TranslateException.Timeout(); }
        catch (HttpRequestException) { throw TranslateException.Network(); }
    }

    static string? ErrorText(string body)
    {
        try { using var d = JsonDocument.Parse(body); return d.RootElement.TryGetProperty("error", out var m) ? m.GetString() : null; }
        catch (JsonException) { return null; }
    }
}

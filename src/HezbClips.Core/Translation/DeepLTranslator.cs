using System.Net;
using System.Text.Json;

namespace HezbClips.Core.Translation;

/// <summary>DeepL API (Free or Pro): the endpoint follows the key (Free keys end with ":fx"). Text goes in a form-encoded POST,
/// the key in the Authorization header; nothing about the text is logged.</summary>
public sealed class DeepLTranslator(HttpClient http, string apiKey) : ITranslator
{
    public const string FreeUrl = "https://api-free.deepl.com/v2/translate";
    public const string ProUrl = "https://api.deepl.com/v2/translate";
    /// <summary>DeepL accepts at most 128 KiB per request body; stay clearly below, counting the percent-encoded size.</summary>
    public const int MaxEncodedBytes = 100 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public string ServiceName => "DeepL";

    public static string EndpointFor(string key) => key.Trim().EndsWith(":fx", StringComparison.OrdinalIgnoreCase) ? FreeUrl : ProUrl;

    /// <summary>DeepL target codes (English and Portuguese need a variant).</summary>
    public static string TargetCode(string lang) => lang switch { "en" => "EN-US", "pt" => "PT-BR", _ => lang.ToUpperInvariant() };

    static int Encoded(string s) => Uri.EscapeDataString(s).Length;

    public async Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new TranslateException(TranslateError.Config, 0, HezbClips.Core.Localization.Loc.T("Chưa nhập khóa API."));
        if (string.IsNullOrWhiteSpace(text)) return "";
        var url = EndpointFor(apiKey);
        var parts = new List<string>();
        foreach (var piece in TextSplitter.Split(text, MaxEncodedBytes, Encoded))
            parts.Add(await SendAsync(url, piece, targetLanguage, ct));
        return string.Join("\n", parts);
    }

    async Task<string> SendAsync(string url, string piece, string target, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("text", piece), new KeyValuePair<string, string>("target_lang", TargetCode(target)) }),
        };
        req.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + apiKey.Trim());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(Timeout);
        try
        {
            using var resp = await http.SendAsync(req, cts.Token);
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            if (!resp.IsSuccessStatusCode) throw TranslateException.FromStatus((int)resp.StatusCode, ErrorText(body));
            try
            {
                using var doc = JsonDocument.Parse(body);
                var arr = doc.RootElement.GetProperty("translations");
                return string.Concat(arr.EnumerateArray().Select(t => t.GetProperty("text").GetString() ?? ""));
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { throw TranslateException.Invalid(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw TranslateException.Timeout(); }
        catch (HttpRequestException) { throw TranslateException.Network(); }
    }

    static string? ErrorText(string body)
    {
        try { using var d = JsonDocument.Parse(body); return d.RootElement.TryGetProperty("message", out var m) ? m.GetString() : null; }
        catch (JsonException) { return null; }
    }
}

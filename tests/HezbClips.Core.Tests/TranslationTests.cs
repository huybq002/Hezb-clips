using System.Net;
using System.Text;
using System.Text.Json;
using HezbClips.Core.Settings;
using HezbClips.Core.Translation;

namespace HezbClips.Core.Tests;

public class TranslationTests
{
    sealed class FakeHandler(Func<HttpRequestMessage, string, (HttpStatusCode, string)> f) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Req, string Body)> Calls { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r, body));
            var (code, text) = f(r, body);
            return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    static (HttpClient, FakeHandler) Client(Func<HttpRequestMessage, string, (HttpStatusCode, string)> f) { var h = new FakeHandler(f); return (new HttpClient(h), h); }
    static (HttpStatusCode, string) Ok(string json) => (HttpStatusCode.OK, json);
    static string DeepLJson(string t) => JsonSerializer.Serialize(new { translations = new[] { new { detected_source_language = "ZH", text = t } } });

    // ---- DeepL ----
    [Theory]
    [InlineData("abc:fx", "https://api-free.deepl.com/v2/translate")]
    [InlineData("ABC:FX", "https://api-free.deepl.com/v2/translate")]
    [InlineData("abc-def-123", "https://api.deepl.com/v2/translate")]
    public async Task DeepL_url_follows_key_suffix_and_header_carries_the_key(string key, string url)
    {
        var (http, h) = Client((_, _) => Ok(DeepLJson("Xin chào")));
        Assert.Equal("Xin chào", await new DeepLTranslator(http, key).TranslateAsync("你好", "vi"));
        var (req, _) = Assert.Single(h.Calls);
        Assert.Equal(url, req.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("DeepL-Auth-Key " + key, req.Headers.GetValues("Authorization").Single());
    }

    [Fact] public async Task DeepL_form_body_is_urlencoded_utf8_and_decodes_back()
    {
        var (http, h) = Client((_, _) => Ok(DeepLJson("x")));
        await new DeepLTranslator(http, "k").TranslateAsync("你好，世界。& a=b\nこんにちは 안녕", "en");
        var body = h.Calls[0].Body;
        Assert.Equal("application/x-www-form-urlencoded", h.Calls[0].Req.Content!.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("你", body); // percent-encoded, not raw
        var form = body.Split('&').Select(p => p.Split('=')).ToDictionary(a => a[0], a => Uri.UnescapeDataString(a[1].Replace('+', ' ')));
        Assert.Equal("你好，世界。& a=b\nこんにちは 안녕", form["text"]);
        Assert.Equal("EN-US", form["target_lang"]);
    }

    [Theory] [InlineData("vi", "VI")] [InlineData("zh", "ZH")] [InlineData("ja", "JA")] [InlineData("ko", "KO")] [InlineData("en", "EN-US")]
    public void DeepL_target_codes(string lang, string expected) => Assert.Equal(expected, DeepLTranslator.TargetCode(lang));

    [Fact] public async Task DeepL_without_key_is_a_config_error_and_sends_nothing()
    {
        var (http, h) = Client((_, _) => Ok(DeepLJson("x")));
        var ex = await Assert.ThrowsAsync<TranslateException>(() => new DeepLTranslator(http, " ").TranslateAsync("a", "vi"));
        Assert.Equal(TranslateError.Config, ex.Kind); Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(401, TranslateError.BadKey)] [InlineData(403, TranslateError.BadKey)] [InlineData(429, TranslateError.RateLimited)]
    [InlineData(456, TranslateError.QuotaExceeded)] [InlineData(400, TranslateError.BadRequest)] [InlineData(500, TranslateError.Server)]
    [InlineData(503, TranslateError.Server)]
    public async Task Error_status_maps_to_kind_and_message_never_has_the_text(int status, TranslateError kind)
    {
        var (http, _) = Client((_, _) => ((HttpStatusCode)status, "{\"message\":\"boom\"}"));
        var ex = await Assert.ThrowsAsync<TranslateException>(() => new DeepLTranslator(http, "k").TranslateAsync("SECRET-TEXT", "vi"));
        Assert.Equal(kind, ex.Kind); Assert.Equal(status, ex.Status);
        Assert.DoesNotContain("SECRET-TEXT", ex.Message);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact] public async Task Garbage_response_is_invalid_response()
    {
        var (http, _) = Client((_, _) => Ok("<html>not json</html>"));
        Assert.Equal(TranslateError.InvalidResponse, (await Assert.ThrowsAsync<TranslateException>(() => new DeepLTranslator(http, "k").TranslateAsync("a", "vi"))).Kind);
        var (http2, _) = Client((_, _) => Ok("{\"other\":1}"));
        Assert.Equal(TranslateError.InvalidResponse, (await Assert.ThrowsAsync<TranslateException>(() => new LibreTranslateTranslator(http2, "http://127.0.0.1:5000").TranslateAsync("a", "vi"))).Kind);
    }

    sealed class ThrowHandler(Exception e) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw e;
    }
    sealed class HangHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return null!; }
    }

    [Fact] public async Task Network_failure_maps_to_network_error()
    {
        var t = new DeepLTranslator(new HttpClient(new ThrowHandler(new HttpRequestException("down"))), "k");
        Assert.Equal(TranslateError.Network, (await Assert.ThrowsAsync<TranslateException>(() => t.TranslateAsync("a", "vi"))).Kind);
    }

    [Fact] public async Task Caller_cancellation_is_cancellation_not_timeout()
    {
        using var cts = new CancellationTokenSource(50);
        var t = new LibreTranslateTranslator(new HttpClient(new HangHandler()), "http://localhost:5000");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.TranslateAsync("a", "vi", cts.Token));
    }

    [Fact] public void Timeout_is_15_seconds() { Assert.Equal(15, DeepLTranslator.Timeout.TotalSeconds); Assert.Equal(15, LibreTranslateTranslator.Timeout.TotalSeconds); }

    // ---- splitting ----
    [Fact] public async Task DeepL_splits_long_text_by_lines_under_the_limit_and_joins_back()
    {
        var line = new string('字', 6000); // percent-encoded: 9 chars each -> over the limit with 2 lines
        var text = string.Join("\n", Enumerable.Repeat(line, 4));
        var (http, h) = Client((r, body) => Ok(DeepLJson("T" + h2(body))));
        string h2(string b) => b.Length.ToString();
        var result = await new DeepLTranslator(http, "k").TranslateAsync(text, "vi");
        Assert.True(h.Calls.Count >= 2);
        Assert.All(h.Calls, c => Assert.True(c.Body.Length < 128 * 1024));
        Assert.Equal(h.Calls.Count, result.Split('\n').Length);
    }

    [Fact] public void Splitter_keeps_lines_whole_and_roundtrips()
    {
        var text = "aaaa\nbbbb\ncccc\n\ndddd";
        var parts = TextSplitter.Split(text, 10);
        Assert.All(parts, p => Assert.True(p.Length <= 10));
        Assert.Equal(text, string.Join("\n", parts));
        Assert.Equal(new[] { "short" }, TextSplitter.Split("short", 100));
        Assert.Equal(new[] { "" }, TextSplitter.Split("", 100));
    }

    [Fact] public void Splitter_cuts_an_overlong_line_without_splitting_surrogates()
    {
        var line = string.Concat(Enumerable.Repeat("😀", 20)); // 40 UTF-16 chars
        var parts = TextSplitter.Split(line, 7);
        Assert.All(parts, p => Assert.True(p.Length <= 7 && p.Length % 2 == 0));
        Assert.Equal(line, string.Concat(parts));
    }

    // ---- LibreTranslate ----
    [Fact] public async Task Libre_posts_json_to_translate_with_optional_key()
    {
        var (http, h) = Client((_, _) => Ok("{\"translatedText\":\"Xin chào thế giới\"}"));
        var t = new LibreTranslateTranslator(http, "http://127.0.0.1:5000/", "sekret");
        Assert.Equal("Xin chào thế giới", await t.TranslateAsync("你好，世界", "vi"));
        var (req, body) = Assert.Single(h.Calls);
        Assert.Equal("http://127.0.0.1:5000/translate", req.RequestUri!.ToString());
        Assert.Equal("application/json", req.Content!.Headers.ContentType!.MediaType);
        using var d = JsonDocument.Parse(body);
        Assert.Equal("你好，世界", d.RootElement.GetProperty("q").GetString());
        Assert.Equal("auto", d.RootElement.GetProperty("source").GetString());
        Assert.Equal("vi", d.RootElement.GetProperty("target").GetString());
        Assert.Equal("text", d.RootElement.GetProperty("format").GetString());
        Assert.Equal("sekret", d.RootElement.GetProperty("api_key").GetString());
    }

    [Fact] public async Task Libre_without_key_has_no_api_key_field()
    {
        var (http, h) = Client((_, _) => Ok("{\"translatedText\":\"x\"}"));
        await new LibreTranslateTranslator(http, "http://localhost:5000").TranslateAsync("a", "en");
        Assert.DoesNotContain("api_key", h.Calls[0].Body);
    }

    [Fact] public async Task Libre_403_is_bad_key_and_400_carries_server_text()
    {
        var (h403, _) = Client((_, _) => (HttpStatusCode.Forbidden, "{\"error\":\"Invalid API key\"}"));
        Assert.Equal(TranslateError.BadKey, (await Assert.ThrowsAsync<TranslateException>(() => new LibreTranslateTranslator(h403, "http://localhost:1").TranslateAsync("a", "vi"))).Kind);
        var (h400, _) = Client((_, _) => (HttpStatusCode.BadRequest, "{\"error\":\"text too long\"}"));
        var ex = await Assert.ThrowsAsync<TranslateException>(() => new LibreTranslateTranslator(h400, "http://localhost:1").TranslateAsync("a", "vi"));
        Assert.Equal(TranslateError.BadRequest, ex.Kind); Assert.Contains("text too long", ex.Message);
    }

    [Theory]
    [InlineData("http://localhost:5000", true)] [InlineData("http://127.0.0.1:5000", true)] [InlineData("http://192.168.1.20", true)]
    [InlineData("http://10.0.0.5:5000", true)] [InlineData("http://172.16.0.1", true)] [InlineData("http://172.31.255.1", true)]
    [InlineData("http://[::1]:5000", true)] [InlineData("http://nas", true)] [InlineData("http://box.local", true)]
    [InlineData("http://172.32.0.1", false)] [InlineData("http://8.8.8.8", false)] [InlineData("http://translate.example.com", false)]
    [InlineData("https://translate.example.com", true)] [InlineData("https://libretranslate.com/", true)]
    [InlineData("ftp://localhost", false)] [InlineData("localhost:5000", false)] [InlineData("", false)]
    public void Libre_http_only_for_local_or_private_https_anywhere(string url, bool usable) =>
        Assert.Equal(usable, LibreTranslateTranslator.EndpointFor(url) is not null);

    [Fact] public async Task Libre_bad_address_is_a_config_error_and_sends_nothing()
    {
        var (http, h) = Client((_, _) => Ok("{}"));
        var ex = await Assert.ThrowsAsync<TranslateException>(() => new LibreTranslateTranslator(http, "http://evil.example.com").TranslateAsync("a", "vi"));
        Assert.Equal(TranslateError.Config, ex.Kind); Assert.Empty(h.Calls);
    }

    [Fact] public void Libre_endpoint_keeps_a_path_prefix() =>
        Assert.Equal("https://host.example/lt/translate", LibreTranslateTranslator.EndpointFor("https://host.example/lt/")!.ToString());

    // ---- settings, consent, DPAPI ----
    [Fact] public void Translation_is_off_by_default_with_safe_defaults()
    {
        var s = new AppSettings();
        Assert.False(s.TranslateEnabled); Assert.Equal("", s.TranslateKeyProtected); Assert.Equal("", s.TranslateConsent);
        Assert.Equal("vie+eng", s.OcrLanguages);
        Assert.False(TranslateConfig.IsReady(s));
    }

    [Fact] public void Ready_needs_enabled_plus_key_or_usable_address()
    {
        var s = new AppSettings { TranslateEnabled = true, TranslateProvider = "deepl" };
        Assert.False(TranslateConfig.IsReady(s));
        s.TranslateKeyProtected = "abc"; Assert.True(TranslateConfig.IsReady(s));
        s.TranslateEnabled = false; Assert.False(TranslateConfig.IsReady(s));
        s.TranslateEnabled = true; s.TranslateProvider = "libre"; Assert.False(TranslateConfig.IsReady(s));
        s.TranslateUrl = "http://evil.example.com"; Assert.False(TranslateConfig.IsReady(s));
        s.TranslateUrl = "http://localhost:5000"; Assert.True(TranslateConfig.IsReady(s));
    }

    [Fact] public void Consent_is_asked_until_given_and_again_when_the_service_changes()
    {
        var s = new AppSettings { TranslateEnabled = true, TranslateProvider = "deepl" };
        Assert.True(TranslateConfig.NeedsConsent(s));
        TranslateConfig.GiveConsent(s);
        Assert.False(TranslateConfig.NeedsConsent(s));
        s.TranslateProvider = "libre"; s.TranslateUrl = "http://localhost:5000";
        Assert.True(TranslateConfig.NeedsConsent(s));
        TranslateConfig.GiveConsent(s);
        Assert.False(TranslateConfig.NeedsConsent(s));
        s.TranslateUrl = "http://192.168.1.2:5000";
        Assert.True(TranslateConfig.NeedsConsent(s));
        Assert.Equal("192.168.1.2:5000", TranslateConfig.ServiceName(s));
        s.TranslateProvider = "deepl"; Assert.Equal("DeepL", TranslateConfig.ServiceName(s));
    }

    [Fact] public void Create_picks_translator_for_provider()
    {
        var http = new HttpClient();
        var s = new AppSettings { TranslateProvider = "deepl", TranslateKeyProtected = KeyProtector.IsAvailable ? KeyProtector.Protect("k:fx") : "" };
        Assert.IsType<DeepLTranslator>(TranslateConfig.Create(http, s));
        s.TranslateProvider = "libre"; s.TranslateUrl = "http://localhost:5000";
        Assert.IsType<LibreTranslateTranslator>(TranslateConfig.Create(http, s));
    }

    [Fact] public void Dpapi_roundtrip_is_not_plaintext_and_survives_cjk()
    {
        if (!KeyProtector.IsAvailable) return;
        var key = "abcd-1234:fx-鍵";
        var p = KeyProtector.Protect(key);
        Assert.NotEqual(key, p); Assert.DoesNotContain("abcd", p); Assert.DoesNotContain("abcd", Encoding.UTF8.GetString(Convert.FromBase64String(p)));
        Assert.Equal(key, KeyProtector.Unprotect(p));
        Assert.Equal("", KeyProtector.Protect(""));
        Assert.Null(KeyProtector.Unprotect(""));
        Assert.Null(KeyProtector.Unprotect("not base64 !!"));
        Assert.Null(KeyProtector.Unprotect(Convert.ToBase64String(new byte[] { 1, 2, 3 })));
    }

    [Fact] public void Settings_file_never_contains_the_plain_key()
    {
        if (!KeyProtector.IsAvailable) return;
        var path = Path.Combine(Directory.CreateTempSubdirectory("tr").FullName, "settings.json");
        var store = new SettingsStore(path);
        store.Save(new AppSettings { TranslateEnabled = true, TranslateKeyProtected = KeyProtector.Protect("PLAIN-KEY-123"), OcrLanguages = "vie+eng+jpn" });
        var json = File.ReadAllText(path);
        Assert.DoesNotContain("PLAIN-KEY-123", json);
        var back = store.Load();
        Assert.Equal("vie+eng+jpn", back.OcrLanguages);
        Assert.Equal("PLAIN-KEY-123", KeyProtector.Unprotect(back.TranslateKeyProtected));
    }

    [Fact] public void Target_language_list_has_the_required_codes()
    {
        var codes = TranslateLanguages.All.Select(l => l.Code).ToList();
        foreach (var c in new[] { "vi", "en", "zh", "ja", "ko", "fr", "de", "es", "ru", "th" }) Assert.Contains(c, codes);
        Assert.Equal("vi", TranslateLanguages.Normalize("xx"));
        Assert.Equal("ja", TranslateLanguages.Normalize("ja"));
    }
}

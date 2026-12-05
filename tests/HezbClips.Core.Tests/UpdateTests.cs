using System.Net;
using System.Security.Cryptography;
using System.Text;
using HezbClips.Core.Settings;
using HezbClips.Core.Tools;

namespace HezbClips.Core.Tests;

public class UpdateTests
{
    sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Seen.Add(r); return Task.FromResult(f(r)); }
    }

    static HttpResponseMessage Text(string s, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    static HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };

    const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    const string Setup = "https://github.com/huybq002/Hezb-clips/releases/download/v1.0.1/HezbClips-Setup-1.0.1.exe";

    static string Release(string tag = "v1.0.1", string assets = "", bool draft = false, bool prerelease = false, string body = "Fixes") =>
        $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},"body":"{{body}}","assets":[{{assets}}]}""";

    static string SetupAsset(string? digest = "sha256:" + Sha, string url = Setup) =>
        $$"""{"name":"HezbClips-Setup-1.0.1.exe","browser_download_url":"{{url}}"{{(digest is null ? "" : $",\"digest\":\"{digest}\"")}} }""";

    const string ShaAsset = """{"name":"HezbClips-Setup-1.0.1.exe.sha256","browser_download_url":"https://github.com/huybq002/Hezb-clips/releases/download/v1.0.1/HezbClips-Setup-1.0.1.exe.sha256"}""";

    static (UpdateChecker, FakeHandler) Checker(Func<HttpRequestMessage, HttpResponseMessage> f)
    {
        var h = new FakeHandler(f);
        return (new UpdateChecker(new HttpClient(h)), h);
    }

    static readonly Version V100 = new(1, 0, 0);

    [Theory]
    [InlineData("1.0.1", "1.0.1")] [InlineData("v1.0.1", "1.0.1")] [InlineData("V2.1", "2.1")] [InlineData(" 1.0.10 ", "1.0.10")]
    public void ParseVersion_accepts_v_prefix(string text, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseVersion(text));

    [Theory] [InlineData("")] [InlineData("abc")] [InlineData("1.0.1-beta")] [InlineData("v")]
    public void ParseVersion_rejects_junk(string text) => Assert.Null(UpdateChecker.ParseVersion(text));

    [Fact] public void Version_1_0_10_is_newer_than_1_0_9() =>
        Assert.True(UpdateChecker.ParseVersion("1.0.10")! > UpdateChecker.ParseVersion("v1.0.9")!);

    [Fact] public async Task GitHub_json_with_digest_is_parsed()
    {
        var (c, h) = Checker(_ => Text(Release(assets: SetupAsset())));
        var info = await c.CheckAsync("", V100);
        Assert.Equal("1.0.1", info!.Version); Assert.Equal(Setup, info.Url); Assert.Equal("Fixes", info.Notes); Assert.Equal(Sha, info.Sha256);
        Assert.Equal(UpdateChecker.GitHubLatestUrl, h.Seen[0].RequestUri!.ToString());
        Assert.Equal("HezbClips-Updater", h.Seen[0].Headers.UserAgent.ToString());
        Assert.Contains("application/vnd.github+json", h.Seen[0].Headers.GetValues("Accept"));
    }

    [Fact] public async Task GitHub_json_falls_back_to_the_sha256_asset()
    {
        var (c, _) = Checker(r => r.RequestUri!.AbsolutePath.EndsWith(".sha256")
            ? Text(Sha.ToUpperInvariant() + "  HezbClips-Setup-1.0.1.exe\n")
            : Text(Release(assets: SetupAsset(digest: null) + "," + ShaAsset)));
        var info = await c.CheckAsync(UpdateChecker.GitHubLatestUrl, V100);
        Assert.Equal(Sha, info!.Sha256);
    }

    [Fact] public async Task GitHub_json_without_any_sha_still_reports_the_update_but_with_no_hash()
    {
        var (c, _) = Checker(_ => Text(Release(assets: SetupAsset(digest: null))));
        Assert.Null((await c.CheckAsync("", V100))!.Sha256);
    }

    [Fact] public async Task No_installer_asset_means_no_update()
    {
        var (c, _) = Checker(_ => Text(Release(assets: """{"name":"source.zip","browser_download_url":"https://github.com/x/source.zip"}""")));
        Assert.Null(await c.CheckAsync("", V100));
    }

    [Fact] public async Task Prerelease_and_draft_are_ignored()
    {
        var (p, _) = Checker(_ => Text(Release(assets: SetupAsset(), prerelease: true)));
        Assert.Null(await p.CheckAsync("", V100));
        var (d, _) = Checker(_ => Text(Release(assets: SetupAsset(), draft: true)));
        Assert.Null(await d.CheckAsync("", V100));
    }

    [Fact] public async Task Same_or_older_release_is_no_update()
    {
        var (c, _) = Checker(_ => Text(Release(assets: SetupAsset())));
        Assert.Null(await c.CheckAsync("", new Version(1, 0, 1)));
        Assert.Null(await c.CheckAsync("", new Version(1, 1, 0)));
    }

    [Fact] public async Task Download_url_outside_github_is_refused()
    {
        var (c, _) = Checker(_ => Text(Release(assets: SetupAsset(url: "https://evil.example.com/HezbClips-Setup-1.0.1.exe"))));
        await Assert.ThrowsAsync<UpdateCheckException>(() => c.CheckAsync("", V100));
    }

    [Theory]
    [InlineData("https://github.com/a/b.exe", true)]
    [InlineData("https://objects.githubusercontent.com/x", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("http://github.com/a", false)]
    [InlineData("https://evilgithub.com/a", false)]
    [InlineData("https://github.com.evil.io/a", false)]
    [InlineData("https://example.com/a", false)]
    public void Host_allow_list(string url, bool ok) => Assert.Equal(ok, UpdateChecker.IsAllowedDownloadHost(new Uri(url)));

    [Fact] public void Host_allow_list_is_configurable() =>
        Assert.True(UpdateChecker.IsAllowedDownloadHost(new Uri("https://cdn.example.com/a"), ["example.com"]));

    [Fact] public async Task Json_feed_still_works_for_other_urls()
    {
        var (c, h) = Checker(_ => Text("""{"version":"v1.2.0","url":"https://example.com/a.exe","notes":"n","sha256":"x"}"""));
        var info = await c.CheckAsync("https://example.com/feed.json", V100);
        Assert.Equal("v1.2.0", info!.Version);
        Assert.Equal("https://example.com/feed.json", h.Seen[0].RequestUri!.ToString());
    }

    [Fact] public async Task Download_without_sha_is_refused_and_nothing_is_fetched()
    {
        var (c, h) = Checker(_ => Bytes([1]));
        var dir = Directory.CreateTempSubdirectory("upd").FullName;
        await Assert.ThrowsAsync<InvalidOperationException>(() => c.DownloadAsync(new UpdateInfo("1.0.1", Setup, "", null), dir));
        await Assert.ThrowsAsync<InvalidOperationException>(() => c.DownloadAsync(new UpdateInfo("1.0.1", Setup, "", "not-a-hash"), dir));
        Assert.Empty(h.Seen); Assert.Empty(Directory.GetFileSystemEntries(dir));
        Directory.Delete(dir, true);
    }

    [Fact] public async Task Sha_mismatch_deletes_the_file()
    {
        var (c, _) = Checker(_ => Bytes(Encoding.UTF8.GetBytes("payload")));
        var dir = Directory.CreateTempSubdirectory("upd").FullName;
        await Assert.ThrowsAsync<InvalidDataException>(() => c.DownloadAsync(new UpdateInfo("1.0.1", Setup, "", Sha), dir));
        Assert.Empty(Directory.GetFileSystemEntries(dir));
        Directory.Delete(dir, true);
    }

    [Fact] public async Task Good_download_leaves_only_the_verified_installer()
    {
        var body = Encoding.UTF8.GetBytes("payload");
        var (c, _) = Checker(_ => Bytes(body));
        var dir = Directory.CreateTempSubdirectory("upd").FullName;
        var path = await c.DownloadAsync(new UpdateInfo("1.0.1", Setup, "", Convert.ToHexString(SHA256.HashData(body))), dir);
        Assert.Equal("HezbClips-Setup-1.0.1.exe", Path.GetFileName(path));
        Assert.Single(Directory.GetFileSystemEntries(dir));
        UpdateChecker.CleanupDownloads(dir);
        Assert.Empty(Directory.GetFileSystemEntries(dir));
        Directory.Delete(dir, true);
    }

    [Fact] public async Task Cancelled_download_leaves_nothing()
    {
        var (c, _) = Checker(_ => Bytes([1, 2, 3]));
        var dir = Directory.CreateTempSubdirectory("upd").FullName;
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.DownloadAsync(new UpdateInfo("1.0.1", Setup, "", Sha), dir, null, cts.Token));
        Assert.Empty(Directory.GetFileSystemEntries(dir));
        Directory.Delete(dir, true);
    }

    [Fact] public void Auto_check_is_throttled_to_24_hours()
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var s = new AppSettings();
        Assert.True(UpdatePolicy.ShouldAutoCheck(s, now, recording: false));                 // never checked
        s.LastUpdateCheck = now.AddHours(-23);
        Assert.False(UpdatePolicy.ShouldAutoCheck(s, now, false));
        s.LastUpdateCheck = now.AddHours(-24);
        Assert.True(UpdatePolicy.ShouldAutoCheck(s, now, false));
        s.LastUpdateCheck = now.AddHours(3);                                                  // clock went backwards
        Assert.True(UpdatePolicy.ShouldAutoCheck(s, now, false));
    }

    [Fact] public void Auto_check_waits_while_recording_or_when_switched_off()
    {
        var now = DateTime.UtcNow;
        Assert.False(UpdatePolicy.ShouldAutoCheck(new AppSettings(), now, recording: true));
        Assert.False(UpdatePolicy.ShouldAutoCheck(new AppSettings { AutoCheckUpdates = false }, now, false));
    }

    [Theory] [InlineData(HttpStatusCode.Forbidden)] [InlineData(HttpStatusCode.TooManyRequests)] [InlineData(HttpStatusCode.NotFound)] [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Http_errors_are_explained_on_manual_and_quiet_on_automatic(HttpStatusCode code)
    {
        var (c, _) = Checker(_ => Text("{}", code));
        var ex = await Assert.ThrowsAsync<UpdateCheckException>(() => c.CheckAsync("", V100));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Null(await Auto(c));
    }

    [Fact] public async Task Offline_is_explained_on_manual_and_quiet_on_automatic()
    {
        var c = new UpdateChecker(new HttpClient(new ThrowingHandler()));
        await Assert.ThrowsAsync<UpdateCheckException>(() => c.CheckAsync("", V100));
        Assert.Null(await Auto(c));
    }

    [Fact] public async Task Garbage_answer_is_handled_quietly()
    {
        var (c, _) = Checker(_ => Text("<html>not json</html>"));
        await Assert.ThrowsAsync<UpdateCheckException>(() => c.CheckAsync("", V100));
        Assert.Null(await Auto(c));
        var (j, _) = Checker(_ => Text("<html>"));
        await Assert.ThrowsAsync<FormatException>(() => j.CheckAsync("https://example.com/feed.json", V100));
    }

    static Task<UpdateInfo?> Auto(UpdateChecker c, AppSettings? s = null, bool recording = false) =>
        c.AutoCheckAsync(s ?? new AppSettings(), V100, recording, DateTime.UtcNow, () => { });

    [Fact] public async Task Auto_check_reports_update_and_only_remembers_a_nothing_new_answer()
    {
        var (c, h) = Checker(_ => Text(Release(assets: SetupAsset())));
        var s = new AppSettings();
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("1.0.1", (await c.AutoCheckAsync(s, V100, false, now, () => { }))!.Version);
        Assert.Equal(default, s.LastUpdateCheck);                       // update waiting: look again next time
        Assert.NotNull(await c.AutoCheckAsync(s, V100, false, now.AddMinutes(5), () => { }));
        Assert.Equal(2, h.Seen.Count);
        Assert.Null(await c.AutoCheckAsync(new AppSettings(), V100, recording: true, now, () => { }));
        Assert.Equal(2, h.Seen.Count);
        Assert.Null(await c.AutoCheckAsync(s, new Version(1, 0, 1), false, now, () => { })); // up to date: stamped
        Assert.Equal(now, s.LastUpdateCheck);
    }

    [Fact] public async Task Throttle_applies_after_a_nothing_new_answer()
    {
        var (c, h) = Checker(_ => Text(Release(assets: SetupAsset())));
        var s = new AppSettings(); var v = new Version(1, 0, 1);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        await c.AutoCheckAsync(s, v, false, now, () => { });
        await c.AutoCheckAsync(s, v, false, now.AddHours(1), () => { });                       // start: 24 h not over
        Assert.Single(h.Seen);
        await c.AutoCheckAsync(s, v, false, now.AddHours(1), () => { }, UpdatePolicy.SettingsInterval); // Settings: 1 h is enough
        Assert.Equal(2, h.Seen.Count);
        await c.AutoCheckAsync(s, v, false, now.AddHours(1).AddMinutes(30), () => { }, UpdatePolicy.SettingsInterval);
        Assert.Equal(2, h.Seen.Count);
        await c.AutoCheckAsync(s, v, false, now.AddHours(26), () => { });                      // start again after 24 h
        Assert.Equal(3, h.Seen.Count);
    }

    [Fact] public async Task Failed_auto_check_does_not_stamp_the_time()
    {
        var (c, _) = Checker(_ => Text("{}", HttpStatusCode.TooManyRequests));
        var s = new AppSettings();
        Assert.Null(await Auto(c, s));
        Assert.Equal(default, s.LastUpdateCheck);
    }

    sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new HttpRequestException("offline");
    }

    [Fact] public void Empty_feed_setting_resolves_to_github()
    {
        Assert.Equal(UpdateChecker.GitHubLatestUrl, UpdateChecker.ResolveFeedUrl(""));
        Assert.Equal(UpdateChecker.GitHubLatestUrl, UpdateChecker.ResolveFeedUrl("  "));
        Assert.Equal("https://x.test/f.json", UpdateChecker.ResolveFeedUrl(" https://x.test/f.json "));
    }
}

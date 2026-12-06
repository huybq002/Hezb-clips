using HezbClips.Core.Imaging;

namespace HezbClips.Core.Tests;

public class OcrDataTests
{
    sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(f(r));
    }

    static string Hex(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant();
    static string TmpDir() => Directory.CreateTempSubdirectory("ocrdata").FullName;

    static IReadOnlyList<OcrData.DataFile> Pinned(byte[] vie, byte[] eng, string? wrongVie = null) => new[]
    {
        new OcrData.DataFile("vie.traineddata", "https://x/vie", wrongVie ?? Hex(vie), vie.Length),
        new OcrData.DataFile("eng.traineddata", "https://x/eng", Hex(eng), eng.Length),
    };

    static HttpClient Serve(byte[] vie, byte[] eng) => new(new FakeHandler(r =>
        new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(r.RequestUri!.AbsolutePath == "/vie" ? vie : eng) }));

    [Fact] public void Pinned_urls_are_fixed_tag_and_hashes_look_valid()
    {
        foreach (var f in OcrData.Files)
        {
            Assert.Contains("/4.1.0/", f.Url);
            Assert.Matches("^[0-9a-f]{64}$", f.Sha256);
        }
        Assert.Equal("vie+eng", OcrData.Languages);
    }

    [Fact] public void Candidates_are_app_tools_then_local_appdata()
    {
        var c = OcrData.Candidates(@"C:\app", @"C:\Users\u\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\app", "tools", "tessdata"), c[0]);
        Assert.Equal(Path.Combine(@"C:\Users\u\AppData\Local", "HezbClips", "tessdata"), c[1]);
    }

    [Fact] public void FindDir_needs_every_file_and_prefers_first()
    {
        byte[] a = [1, 2], b = [3];
        var files = Pinned(a, b);
        var d1 = TmpDir(); var d2 = TmpDir();
        File.WriteAllBytes(Path.Combine(d1, "vie.traineddata"), a); // incomplete
        File.WriteAllBytes(Path.Combine(d2, "vie.traineddata"), a); File.WriteAllBytes(Path.Combine(d2, "eng.traineddata"), b);
        Assert.Equal(d2, OcrData.FindDir([d1, d2], files));
        File.WriteAllBytes(Path.Combine(d1, "eng.traineddata"), b);
        Assert.Equal(d1, OcrData.FindDir([d1, d2], files));
        Assert.Null(OcrData.FindDir([Path.Combine(d1, "nope")], files));
    }

    [Fact] public async Task Ensure_downloads_verifies_and_leaves_no_tmp()
    {
        byte[] vie = [1, 2, 3, 4], eng = [9, 8, 7]; var dir = TmpDir();
        await OcrData.EnsureAsync(Serve(vie, eng), dir, files: Pinned(vie, eng));
        Assert.Equal(vie, File.ReadAllBytes(Path.Combine(dir, "vie.traineddata")));
        Assert.Equal(eng, File.ReadAllBytes(Path.Combine(dir, "eng.traineddata")));
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }

    [Fact] public async Task Ensure_rejects_wrong_hash_and_keeps_nothing()
    {
        byte[] vie = [1, 2, 3, 4], eng = [9, 8, 7]; var dir = TmpDir();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            OcrData.EnsureAsync(Serve(vie, eng), dir, files: Pinned(vie, eng, wrongVie: new string('0', 64))));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact] public async Task Ensure_skips_files_already_there()
    {
        byte[] vie = [1, 2, 3, 4], eng = [9, 8, 7]; var dir = TmpDir(); var calls = 0;
        File.WriteAllBytes(Path.Combine(dir, "vie.traineddata"), vie);
        var http = new HttpClient(new FakeHandler(_ => { calls++; return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(eng) }; }));
        await OcrData.EnsureAsync(http, dir, files: Pinned(vie, eng));
        Assert.Equal(1, calls);
    }

    [Fact] public void VerifySha256_matches_case_insensitively()
    {
        var p = Path.Combine(TmpDir(), "f"); File.WriteAllBytes(p, [5, 6]);
        Assert.True(OcrData.VerifySha256(p, Hex([5, 6]).ToUpperInvariant()));
        Assert.False(OcrData.VerifySha256(p, Hex([5, 7])));
    }

    [Fact] public void Manifest_every_language_has_size_hash_unique_file_and_pinned_url()
    {
        Assert.Equal(new[] { "vie", "eng", "chi_sim", "chi_tra", "jpn", "kor" }, OcrData.All.Select(l => l.Code));
        Assert.Equal(OcrData.All.Count, OcrData.All.Select(l => l.File).Distinct().Count());
        Assert.Equal(OcrData.All.Count, OcrData.All.Select(l => l.Sha256).Distinct().Count());
        foreach (var l in OcrData.All)
        {
            Assert.Equal(l.Code + ".traineddata", l.File);
            Assert.InRange(l.Size, 500_000, 5_000_000);
            Assert.Matches("^[0-9a-f]{64}$", l.Sha256);
            Assert.Equal("https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/4.1.0/" + l.File, l.ToDataFile().Url);
            Assert.False(string.IsNullOrWhiteSpace(l.DisplayName));
        }
    }

    [Fact] public void Default_combination_is_vie_eng_and_Files_matches_it()
    {
        Assert.Equal("vie+eng", OcrData.DefaultLanguages);
        Assert.Equal(new[] { "vie.traineddata", "eng.traineddata" }, OcrData.Files.Select(f => f.Name));
        Assert.Equal("vie+eng", OcrData.Normalize(null));
        Assert.Equal("vie+eng", OcrData.Normalize("  "));
        Assert.Equal("vie+eng", OcrData.Normalize("xx+yy")); // nothing known = default
    }

    [Fact] public void Parse_reads_plus_joined_strings_in_manifest_order()
    {
        Assert.Equal(new[] { "vie", "eng", "jpn" }, OcrData.Parse("vie+eng+jpn").Select(l => l.Code));
        Assert.Equal("vie+eng+jpn", OcrData.Normalize("jpn+eng+vie+jpn"));
        Assert.Equal("eng+kor", OcrData.Normalize("kor+bogus+ENG"));
        Assert.Equal(new[] { "jpn.traineddata", "eng.traineddata" }.OrderBy(x => x), OcrData.FilesFor("jpn+eng").Select(f => f.Name).OrderBy(x => x));
        Assert.Equal("chi_sim+chi_tra", OcrData.Join(new[] { "chi_tra", "chi_sim" }));
    }

    [Fact] public void SeedFrom_copies_only_matching_files_from_other_folders()
    {
        byte[] a = [1, 2, 3], b = [4, 5];
        var files = Pinned(a, b);
        var app = TmpDir(); var user = TmpDir();
        File.WriteAllBytes(Path.Combine(app, "vie.traineddata"), a);
        File.WriteAllBytes(Path.Combine(app, "eng.traineddata"), [9, 9]); // wrong content: must not be copied
        OcrData.SeedFrom(user, [app, user], files);
        Assert.Equal(a, File.ReadAllBytes(Path.Combine(user, "vie.traineddata")));
        Assert.False(File.Exists(Path.Combine(user, "eng.traineddata")));
        Assert.Empty(Directory.GetFiles(user, "*.tmp"));
    }

    [Fact] public void Pick_bar_options_start_with_default_then_single_languages()
    {
        var o = OcrLanguageChoice.Options("vie+eng+jpn");
        Assert.Equal("vie+eng+jpn", o[0].Spec);
        Assert.Equal(new[] { "vie+eng+jpn", "vie", "eng", "chi_sim", "chi_tra", "jpn", "kor" }, o.Select(x => x.Spec));
        var single = OcrLanguageChoice.Options("jpn");
        Assert.Equal(6, single.Count); // "jpn" is not listed twice
        Assert.Equal("jpn", single[0].Spec);
    }

    [Fact] public void Pick_bar_remembers_last_choice_only_while_valid()
    {
        Assert.Equal("kor", OcrLanguageChoice.Resolve("kor", "vie+eng"));
        Assert.Equal("vie+eng", OcrLanguageChoice.Resolve("", "vie+eng"));
        Assert.Equal("vie+eng", OcrLanguageChoice.Resolve("chi_sim+kor", "vie+eng")); // a combination that is no longer offered
        Assert.Equal("vie+eng", OcrLanguageChoice.Resolve(null, null));
    }

    [Fact] public void Settings_toggle_keeps_at_least_one_language()
    {
        Assert.True(OcrLanguageChoice.TryToggle("vie+eng", "jpn", true, out var r1)); Assert.Equal("vie+eng+jpn", r1);
        Assert.True(OcrLanguageChoice.TryToggle(r1, "eng", false, out var r2)); Assert.Equal("vie+jpn", r2);
        Assert.True(OcrLanguageChoice.TryToggle("vie", "jpn", false, out var r3)); Assert.Equal("vie", r3);
        Assert.False(OcrLanguageChoice.TryToggle("vie", "vie", false, out var r4)); Assert.Equal("vie", r4);
    }
}

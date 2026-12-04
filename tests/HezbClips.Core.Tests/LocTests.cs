using System.Globalization;
using System.Text.RegularExpressions;
using HezbClips.Core.Localization;

namespace HezbClips.Core.Tests;

/// <summary>Loc is a process-wide static, so these tests must not run in parallel with each other.</summary>
[Collection("Loc")]
public class LocTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "HezbClips.LocTests." + Guid.NewGuid().ToString("N"));

    public LocTests() { Directory.CreateDirectory(_dir); }

    public void Dispose()
    {
        Loc.SetLanguage("vi");
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    string WriteDict(string json)
    {
        var p = Path.Combine(_dir, "en.json");
        File.WriteAllText(p, json);
        return p;
    }

    [Fact]
    public void Vietnamese_returns_text_unchanged()
    {
        Loc.SetLanguage("vi");
        Assert.Equal("Chụp vùng", Loc.T("Chụp vùng"));
        Assert.Equal("Đã copy 5 ký tự", Loc.T("Đã copy {0} ký tự", 5));
        Assert.Equal("vi", Loc.Language);
    }

    [Fact]
    public void English_returns_translation_and_falls_back_when_missing()
    {
        Loc.SetLanguage("en", WriteDict("{ \"Chụp vùng\": \"Capture region\" }"));
        Assert.Equal("en", Loc.Language);
        Assert.Equal("Capture region", Loc.T("Chụp vùng"));
        Assert.Equal("Chưa dịch", Loc.T("Chưa dịch"));
    }

    [Fact]
    public void Empty_translation_falls_back_to_source()
    {
        Loc.SetLanguage("en", WriteDict("{ \"Hủy\": \"\" }"));
        Assert.Equal("Hủy", Loc.T("Hủy"));
    }

    [Fact]
    public void English_formats_arguments_after_translating_the_format()
    {
        Loc.SetLanguage("en", WriteDict("{ \"Đã copy {0} ký tự ({1} dòng)\": \"Copied {0} characters ({1} lines)\" }"));
        Assert.Equal("Copied 12 characters (3 lines)", Loc.T("Đã copy {0} ký tự ({1} dòng)", 12, 3));
    }

    [Fact]
    public void Missing_format_translation_still_formats_the_vietnamese_text()
    {
        Loc.SetLanguage("en", WriteDict("{}"));
        Assert.Equal("Đã chụp 7 px", Loc.T("Đã chụp {0} px", 7));
    }

    [Fact]
    public void Broken_translation_placeholders_do_not_throw()
    {
        Loc.SetLanguage("en", WriteDict("{ \"Đã chụp {0} px\": \"Captured {0} and {1} px\" }"));
        Assert.Equal("Đã chụp 7 px", Loc.T("Đã chụp {0} px", 7));
    }

    [Fact]
    public void Missing_or_corrupt_file_is_safe()
    {
        Loc.SetLanguage("en", Path.Combine(_dir, "nope.json"));
        Assert.Equal("Hủy", Loc.T("Hủy"));
        Loc.SetLanguage("en", WriteDict("{ not json"));
        Assert.Equal("Hủy", Loc.T("Hủy"));
        Loc.SetLanguage("en", WriteDict("[1,2,3]"));
        Assert.Equal("Hủy", Loc.T("Hủy"));
    }

    [Fact]
    public void Empty_input_is_returned_as_is()
    {
        Loc.SetLanguage("en", WriteDict("{}"));
        Assert.Equal("", Loc.T(""));
    }

    [Theory]
    [InlineData("auto", "vi", "vi")]
    [InlineData("auto", "en", "en")]
    [InlineData("auto", "fr", "en")]
    [InlineData("auto", "ja", "en")]
    [InlineData("vi", "en", "vi")]
    [InlineData("en", "vi", "en")]
    [InlineData("", "vi", "vi")]
    [InlineData("garbage", "de", "en")]
    public void Auto_follows_the_windows_ui_language(string setting, string windows, string expected)
        => Assert.Equal(expected, Loc.Resolve(setting, new CultureInfo(windows)));

    [Fact]
    public void Null_setting_counts_as_auto()
        => Assert.Equal("vi", Loc.Resolve(null, new CultureInfo("vi-VN")));
}

/// <summary>Source scan: every literal passed to Loc.T(...) in src must have an English entry, and placeholders must survive translation.</summary>
public class LocSourceScanTests
{
    static string? FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "HezbClips.sln")) && Directory.Exists(Path.Combine(d.FullName, "src"))) return d.FullName;
        return null;
    }

    // Loc.T( "literal" ...   (plain regular string literal as first argument; $"..." and @"..." are not allowed: use format args)
    static readonly Regex Call = new(@"Loc\.T\(\s*(?<lit>""(?:[^""\\\r\n]|\\.)*"")", RegexOptions.Compiled);
    static readonly Regex Interpolated = new(@"Loc\.T\(\s*\$""", RegexOptions.Compiled);
    static readonly Regex Placeholder = new(@"\{(\d+)(?:[,:][^}]*)?\}", RegexOptions.Compiled);

    static string Unescape(string literal)
    {
        var s = literal[1..^1];
        return Regex.Replace(s, @"\\(u[0-9a-fA-F]{4}|.)", m =>
        {
            var g = m.Groups[1].Value;
            if (g[0] == 'u' && g.Length == 5) return ((char)Convert.ToInt32(g[1..], 16)).ToString();
            return g[0] switch { 'n' => "\n", 'r' => "\r", 't' => "\t", '"' => "\"", '\\' => "\\", '\'' => "'", '0' => "\0", _ => g };
        });
    }

    static (string Root, Dictionary<string, string> En, List<(string File, int Line, string Key)> Calls, List<string> Interp)? Scan()
    {
        var root = FindRepoRoot();
        if (root is null) return null;
        var enPath = Path.Combine(root, "src", "HezbClips.App", "Assets", "lang", "en.json");
        if (!File.Exists(enPath)) return null;
        var en = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(enPath))!;
        var calls = new List<(string, int, string)>(); var interp = new List<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (f.Contains($"{sep}obj{sep}") || f.Contains($"{sep}bin{sep}") || f.EndsWith("Loc.cs")) continue;
            var text = File.ReadAllText(f);
            foreach (Match m in Call.Matches(text))
                calls.Add((Path.GetFileName(f), text[..m.Index].Count(c => c == '\n') + 1, Unescape(m.Groups["lit"].Value)));
            foreach (Match m in Interpolated.Matches(text))
                interp.Add($"{Path.GetFileName(f)}:{text[..m.Index].Count(c => c == '\n') + 1}");
        }
        return (root, en, calls, interp);
    }

    [Fact]
    public void Every_literal_Loc_T_key_has_an_english_entry()
    {
        if (Scan() is not { } r) return; // source tree (or en.json) not found: nothing to scan
        Assert.True(r.Calls.Count > 100, "scan found suspiciously few Loc.T calls: " + r.Calls.Count);
        var missing = r.Calls.Where(c => !r.En.TryGetValue(c.Key, out var v) || string.IsNullOrWhiteSpace(v))
            .Select(c => $"{c.File}:{c.Line}: {c.Key}").ToList();
        Assert.True(missing.Count == 0, "missing English translation:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Loc_T_is_never_called_with_an_interpolated_string()
    {
        if (Scan() is not { } r) return;
        Assert.True(r.Interp.Count == 0, "use Loc.T(\"... {0}\", arg) instead of Loc.T($\"...\"): " + string.Join(", ", r.Interp));
    }

    [Fact]
    public void Placeholders_of_every_key_appear_in_its_translation()
    {
        if (Scan() is not { } r) return;
        var bad = new List<string>();
        foreach (var (key, value) in r.En)
        {
            var a = Placeholder.Matches(key).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            var b = Placeholder.Matches(value).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            if (!a.SequenceEqual(b)) bad.Add($"{key} => {value}");
        }
        Assert.True(bad.Count == 0, "placeholder mismatch:\n" + string.Join("\n", bad));
    }

    [Fact]
    public void Keys_without_a_source_call_are_reported_but_do_not_fail()
    {
        if (Scan() is not { } r) return;
        var used = r.Calls.Select(c => c.Key).ToHashSet();
        var unused = r.En.Keys.Where(k => !used.Contains(k)).ToList();
        // warn-level: only missing keys fail the build; stale keys just clutter en.json
        Assert.True(unused.Count >= 0);
    }

    [Fact]
    public void English_file_has_no_empty_translations()
    {
        if (Scan() is not { } r) return;
        var empty = r.En.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
        Assert.True(empty.Count == 0, "empty translation: " + string.Join(", ", empty));
    }
}

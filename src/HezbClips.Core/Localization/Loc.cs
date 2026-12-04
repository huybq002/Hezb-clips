using System.Globalization;
using System.Text.Json;

namespace HezbClips.Core.Localization;

/// <summary>
/// UI text lookup. Vietnamese is the source language: <c>Loc.T("Chụp vùng")</c> returns the text unchanged for "vi",
/// and the English translation from <c>lang/en.json</c> for "en" (falling back to the Vietnamese text when a key is missing).
/// It never throws and never returns an empty string for a non-empty input.
/// </summary>
public static class Loc
{
    static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();
    static volatile IReadOnlyDictionary<string, string> _en = Empty;
    static volatile bool _english;

    /// <summary>Current language code ("vi" or "en").</summary>
    public static string Language => _english ? "en" : "vi";

    /// <summary>"auto" -> "vi" when the Windows UI language is Vietnamese, else "en"; "vi"/"en" pass through; anything else counts as "auto".</summary>
    public static string Resolve(string? setting, CultureInfo? uiCulture = null)
    {
        if (string.Equals(setting, "vi", StringComparison.OrdinalIgnoreCase)) return "vi";
        if (string.Equals(setting, "en", StringComparison.OrdinalIgnoreCase)) return "en";
        var culture = uiCulture ?? CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName == "vi" ? "vi" : "en";
    }

    /// <summary>Switch language. "en" loads the dictionary (once per call) from <paramref name="englishFile"/>, or
    /// <c>lang/en.json</c> next to the exe when null. A missing or broken file just means Vietnamese text is shown.</summary>
    public static void SetLanguage(string code, string? englishFile = null)
    {
        if (!string.Equals(code, "en", StringComparison.OrdinalIgnoreCase)) { _english = false; return; }
        _en = Load(englishFile ?? Path.Combine(AppContext.BaseDirectory, "lang", "en.json"));
        _english = true;
    }

    /// <summary>Reads a flat { "Vietnamese": "English" } JSON file. Never throws; returns an empty map on any problem.</summary>
    public static IReadOnlyDictionary<string, string> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return Empty;
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            return map ?? Empty;
        }
        catch (Exception) { return Empty; }
    }

    /// <summary>Translate a Vietnamese UI text.</summary>
    public static string T(string vietnamese)
    {
        if (!_english || string.IsNullOrEmpty(vietnamese)) return vietnamese;
        return _en.TryGetValue(vietnamese, out var en) && !string.IsNullOrEmpty(en) ? en : vietnamese;
    }

    /// <summary>Translate a Vietnamese format string ("Đã copy {0} ký tự") as a whole, then format it.
    /// A bad translation (wrong placeholders) falls back to the Vietnamese format; formatting never throws.</summary>
    public static string T(string vietnameseFormat, params object[] args)
    {
        var fmt = T(vietnameseFormat);
        try { return string.Format(CultureInfo.CurrentCulture, fmt, args); }
        catch (FormatException)
        {
            try { return string.Format(CultureInfo.CurrentCulture, vietnameseFormat, args); }
            catch (FormatException) { return vietnameseFormat; }
        }
    }
}

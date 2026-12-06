namespace HezbClips.Core.Imaging;

/// <summary>Language options of the "Copy chữ" pick bar: the configured default combination first, then every single language.
/// The last choice is remembered by its "+"-joined code string.</summary>
public static class OcrLanguageChoice
{
    public sealed record Option(string Spec, string Label);

    /// <summary>Default combination first (labelled with its names), then each single language that is not already the default.</summary>
    public static IReadOnlyList<Option> Options(string? defaultSpec)
    {
        var def = OcrData.Normalize(defaultSpec);
        var list = new List<Option> { new(def, OcrData.DisplayNames(def)) };
        foreach (var l in OcrData.All)
            if (l.Code != def) list.Add(new Option(l.Code, l.DisplayName));
        return list;
    }

    /// <summary>The remembered choice when it is still one of the options, else the default.</summary>
    public static string Resolve(string? last, string? defaultSpec)
    {
        var opts = Options(defaultSpec);
        if (!string.IsNullOrWhiteSpace(last))
        {
            var n = OcrData.Normalize(last);
            if (opts.Any(o => o.Spec == n)) return n;
        }
        return opts[0].Spec;
    }

    /// <summary>Settings checkboxes -> spec; refuses to end up with nothing selected (returns false and keeps <paramref name="current"/>).</summary>
    public static bool TryToggle(string? current, string code, bool on, out string result)
    {
        var codes = OcrData.Parse(current).Select(l => l.Code).ToList();
        if (on) { if (!codes.Contains(code)) codes.Add(code); }
        else codes.Remove(code);
        if (codes.Count == 0) { result = OcrData.Normalize(current); return false; }
        result = OcrData.Join(codes);
        return true;
    }
}

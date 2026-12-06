namespace HezbClips.Core.Documents;

/// <summary>Multi-selection with the usual Ctrl/Shift rules, over an ordered list of keys (file paths). Works on whatever list is
/// currently shown, so it survives filtering and re-sorting; the anchor is remembered by key, not by position.</summary>
public sealed class SelectionModel
{
    readonly HashSet<string> _set = new(StringComparer.OrdinalIgnoreCase);
    string? _anchor;

    public int Count => _set.Count;
    public bool IsSelected(string key) => _set.Contains(key);

    /// <summary>The selected keys in the order of <paramref name="shown"/>.</summary>
    public List<string> Ordered(IReadOnlyList<string> shown) => shown.Where(_set.Contains).ToList();

    /// <summary>Plain click: only this item stays selected.</summary>
    public void Click(string key) { _set.Clear(); _set.Add(key); _anchor = key; }

    /// <summary>Ctrl+click: flip this item, keep the rest; it becomes the anchor.</summary>
    public void CtrlClick(string key) { if (!_set.Remove(key)) _set.Add(key); _anchor = key; }

    /// <summary>Shift+click: everything between the anchor and this item (inclusive). Replaces the selection unless <paramref name="extend"/>
    /// (Ctrl+Shift) is set. With no usable anchor it selects just this item. The anchor does not move.</summary>
    public void ShiftClick(IReadOnlyList<string> shown, string key, bool extend = false)
    {
        int to = IndexOf(shown, key);
        if (to < 0) return;
        int from = _anchor is null ? -1 : IndexOf(shown, _anchor);
        if (from < 0) { from = to; _anchor = key; }
        if (!extend) _set.Clear();
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) _set.Add(shown[i]);
    }

    public void SelectAll(IReadOnlyList<string> shown) { foreach (var k in shown) _set.Add(k); _anchor ??= shown.Count > 0 ? shown[0] : null; }

    public void Clear() { _set.Clear(); _anchor = null; }

    /// <summary>Drop selected keys that are no longer in <paramref name="shown"/> (filtered out or deleted).</summary>
    public void Retain(IReadOnlyList<string> shown)
    {
        var keep = new HashSet<string>(shown, StringComparer.OrdinalIgnoreCase);
        _set.RemoveWhere(k => !keep.Contains(k));
        if (_anchor is not null && !keep.Contains(_anchor)) _anchor = null;
        if (_set.Count == 0) _anchor = null;
    }

    static int IndexOf(IReadOnlyList<string> list, string key)
    {
        for (int i = 0; i < list.Count; i++) if (string.Equals(list[i], key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

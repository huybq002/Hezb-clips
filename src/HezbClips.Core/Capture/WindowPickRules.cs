namespace HezbClips.Core.Capture;

/// <summary>What the window picker knows about a top-level window.</summary>
public readonly record struct WindowFacts(bool Visible, bool Minimized, bool Cloaked, bool ToolWindow, bool AppWindow,
    bool Ours, bool Ignored, int Width, int Height, string ClassName);

/// <summary>Decides which windows can be picked for window recording (pure, so it is unit tested).</summary>
public static class WindowPickRules
{
    public const int MinSize = 16;
    static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
        { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow" };

    public static bool IsPickable(in WindowFacts w)
    {
        if (!w.Visible || w.Minimized || w.Cloaked || w.Ours || w.Ignored) return false;
        if (w.ToolWindow && !w.AppWindow) return false; // tooltips, floating palettes (WS_EX_APPWINDOW overrides)
        if (w.Width < MinSize || w.Height < MinSize) return false;
        return !ShellClasses.Contains(w.ClassName);
    }
}

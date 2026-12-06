namespace HezbClips.Core.Settings;

public enum ExportQuality { P1080 = 1080, P1440 = 1440, P2160 = 2160 }
public enum ImageFormat { Png, WebP, Jpeg }
public enum VideoMode { Auto, Live, Background }
public enum AppTheme { Dark, Light, System }

public class AppSettings
{
    public ExportQuality Quality { get; set; } = ExportQuality.P1080;
    public ExportQuality VideoQuality { get; set; } = ExportQuality.P1080;
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public bool OpenEditorAfterCapture { get; set; } = true;
    public ImageFormat ImageFormat { get; set; } = ImageFormat.Png;
    public VideoMode VideoMode { get; set; } = VideoMode.Auto;
    public bool CaptureSystemAudio { get; set; } = true;
    public bool CaptureMicrophone { get; set; } = false;
    public int Fps { get; set; } = 30;
    public string OutputDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos", "HezbClips");
    public string HotkeyRegionShot { get; set; } = "Ctrl+Alt+S";
    public string HotkeyFullShot { get; set; } = "Ctrl+Alt+F";
    public string HotkeyRecord { get; set; } = "Ctrl+Alt+R";
    public string HotkeyGif { get; set; } = "Ctrl+Alt+G";
    public string HotkeyLibrary { get; set; } = "Ctrl+Alt+L";
    public Dictionary<string, string> EditorKeys { get; set; } = new(EditorShortcuts.Defaults);
    public string HotkeyCopyRegion { get; set; } = "Ctrl+Alt+C";
    public string HotkeyWindowShot { get; set; } = "Ctrl+Alt+W";
    public string HotkeyDelayShot { get; set; } = "Ctrl+Alt+T";
    public string HotkeyPinShot { get; set; } = "Ctrl+Alt+P";
    public string HotkeyScroll { get; set; } = "Ctrl+Alt+K";
    public string HotkeyColorPicker { get; set; } = "Ctrl+Alt+Y";
    public string HotkeyRuler { get; set; } = "Ctrl+Alt+M";
    /// <summary>Colour picker: format of the copied value (HEX, RGB or HSL) and the last picked colours, newest first.</summary>
    public HezbClips.Core.Tools.ColorFormat ColorFormat { get; set; } = HezbClips.Core.Tools.ColorFormat.Hex;
    public List<string> RecentColors { get; set; } = new();
    public string HotkeyPause { get; set; } = "Ctrl+Alt+E";
    public bool AutoCopyAfterCapture { get; set; } = true;
    /// <summary>Settings file format; older files are upgraded on load (see SettingsStore).</summary>
    public int SchemaVersion { get; set; }
    public int DelaySeconds { get; set; } = 3;
    /// <summary>3-2-1 before a recording starts (0 = off). It also hides the audio device start-up from the video.</summary>
    public int RecordCountdownSeconds { get; set; } = 3;
    /// <summary>One tray balloon "Đã quay N phút" when a recording first passes this many minutes (0 = off).</summary>
    public int RecordLongWarningMinutes { get; set; } = 10;
    /// <summary>Stop a recording after this many recorded minutes (0 = off); paused time does not count.</summary>
    public int AutoStopMinutes { get; set; } = 0;
    /// <summary>Pause when there is no keyboard / mouse input for this many seconds and the screen is static (0 = off).</summary>
    public int IdlePauseSeconds { get; set; } = 0;
    /// <summary>Warn (toast, tray tooltip, note after saving) when the machine cannot keep up with a recording.</summary>
    public bool WarnWhenOverloaded { get; set; } = true;
    public int GifFps { get; set; } = 15;
    public int GifWidth { get; set; } = 960;
    public bool ShowClicks { get; set; } = true;
    public bool ShowKeys { get; set; } = false;
    public bool Webcam { get; set; } = false;
    /// <summary>Window recording: show the mouse pointer in the video (only while it is over the window).</summary>
    public bool WindowShowCursor { get; set; } = true;
    public WebcamShape WebcamShape { get; set; } = WebcamShape.Circle;
    public WebcamCorner WebcamCorner { get; set; } = WebcamCorner.BottomRight;
    public WebcamSize WebcamSize { get; set; } = WebcamSize.Medium;
    public int LibraryRetentionDays { get; set; } = 0;
    /// <summary>Empty = the official GitHub releases (resolved in code, see UpdateChecker.ResolveFeedUrl).</summary>
    public string UpdateFeedUrl { get; set; } = "";
    public bool AutoCheckUpdates { get; set; } = true;
    /// <summary>When the last successful update check ran (UTC); the automatic check waits 24 h after it.</summary>
    public DateTime LastUpdateCheck { get; set; }
    /// <summary>Local bridge the browser extension uses to send full-page screenshots (127.0.0.1 only, secret token).</summary>
    public bool BrowserBridgeEnabled { get; set; } = true;
    public string BrowserToken { get; set; } = "";
    public bool StartWithWindows { get; set; } = false;
    /// <summary>UI language: "auto" (Vietnamese when Windows is Vietnamese, else English), "vi" or "en". Missing in older files = "auto".</summary>
    public string Language { get; set; } = "auto";
    /// <summary>OCR languages, Tesseract codes joined by "+" (see OcrData.All); at least one. The "Copy chữ" bar remembers its last choice in <see cref="OcrPickLanguages"/>.</summary>
    public string OcrLanguages { get; set; } = "vie+eng";
    public string OcrPickLanguages { get; set; } = "";
    /// <summary>Opt-in online translation of copied text (off by default: it sends the text to an outside service).</summary>
    public bool TranslateEnabled { get; set; }
    /// <summary>"deepl" or "libre" (a LibreTranslate server at <see cref="TranslateUrl"/>).</summary>
    public string TranslateProvider { get; set; } = "deepl";
    public string TranslateUrl { get; set; } = "";
    /// <summary>API key encrypted with Windows DPAPI (current user), base64. Never stored or logged in plain text.</summary>
    public string TranslateKeyProtected { get; set; } = "";
    /// <summary>Two-letter target language code (vi, en, zh, ja, ko, fr, de, es, ru, th).</summary>
    public string TranslateTarget { get; set; } = "vi";
    /// <summary>Id of the service the user chose "Luôn đồng ý" for ("" = ask every time; see TranslateConfig.ServiceId).</summary>
    public string TranslateConsent { get; set; } = "";
}

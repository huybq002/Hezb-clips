using System.Threading;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using HezbClips.App.Hotkeys;
using HezbClips.App.Tray;
using HezbClips.App.Windows;
using HezbClips.Capture;
using HezbClips.Core.Audio;
using HezbClips.Core.Capture;
using HezbClips.Core.Hardware;
using HezbClips.Core.Hotkeys;
using HezbClips.Core.Imaging;
using HezbClips.Core.Settings;
using HezbClips.Core.Tools;
using HezbClips.Core.Video;
using Microsoft.Win32;
using HezbClips.Core.Localization;

namespace HezbClips.App;

/// <summary>Composition root and user flows: hotkeys/tray -> region select -> capture/record -> popup.</summary>
public sealed class AppController : IDisposable
{
    readonly Application _app;
    readonly string _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HezbClips");
    readonly AppSettings _s;
    readonly SettingsStore _store;
    readonly HardwareProfileStore _hwStore;
    HardwareProfile _profile = new(Environment.ProcessorCount, false, 0, false, 0);
    VideoEncoder _enc = VideoEncoder.Libx264;
    string? _ffmpeg, _esrgan;
    TrayHost? _tray;
    Win32Hotkeys? _hk;
    HotkeyService? _hotkeys;
    IReadOnlyList<HotkeyFailure> _failures = Array.Empty<HotkeyFailure>();
    BackgroundUpscaleQueue? _queue;
    VideoRecorder? _recorder;
    RecordControlBar? _bar;
    MainWindow? _main;
    bool _busy, _recording, _restoreMain;
    RecordingMonitor? _monitor;

    public AppController(Application app)
    {
        _app = app;
        _store = new SettingsStore(Path.Combine(_dataDir, "settings.json"));
        _hwStore = new HardwareProfileStore(Path.Combine(_dataDir, "hardware.json"));
        _s = _store.Load();
    }

    public void Start(bool showMain = true, string? editPath = null)
    {
        ThemeManager.Apply(_s.Theme);
        ForegroundTracker.Start();
        if (string.IsNullOrEmpty(_s.BrowserToken))
        {
            _s.BrowserToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            try { _store.Save(_s); } catch (Exception) { }
        }
        _bridge = new BrowserBridge(() => _s.BrowserToken, OnBrowserPage);
        ApplyBridge();
        _tray = new TrayHost(new (string, Action)[]
        {
            (Loc.T("Chụp vùng"), () => _ = RegionShotAsync()), (Loc.T("Chụp toàn màn hình"), () => _ = FullShotAsync()),
            (Loc.T("Chụp cửa sổ đang focus"), () => _ = WindowShotAsync()), (Loc.T("Chụp trễ"), () => _ = DelayShotAsync()),
            (Loc.T("Chụp vùng và ghim"), () => _ = PinRegionShotAsync()),
            (Loc.T("Chụp cuộn trang"), () => _ = ScrollShotAsync()), (Loc.T("Quay GIF"), () => _ = ToggleRecordAsync(gif: true)),
            (Loc.T("Chọn màu"), ToggleColorPicker), (Loc.T("Thước đo"), () => _ = RulerAsync()),
        }, () => _ = ToggleRecordAsync(), OpenSettings, () => _app.Shutdown(), OpenLibrary);
        _tray.SetRecentColors(_s.RecentColors, _s.ColorFormat, CopyRecentColor);
        _hk = new Win32Hotkeys();
        _hotkeys = new HotkeyService(_hk);
        _hk.Pressed += OnHotkey;
        RegisterHotkeys();
        _esrgan = ToolLocator.FindRealEsrgan();
        _ffmpeg = ToolLocator.FindFfmpeg();
        if (_ffmpeg is null)
            _tray.Balloon("Hezb Clips", Loc.T("Không tìm thấy ffmpeg. Quay video và upscale video bị tắt. Hãy đặt ffmpeg.exe vào thư mục 'tools' cạnh ứng dụng."));
        else
            DetectHardware(force: false);
        if (_failures.Count > 0)
            _tray.Balloon(Loc.T("Phím tắt bị chiếm"), string.Join(", ", _failures.Select(f => f.Combo)) + Loc.T(". Bấm để đổi trong Cài đặt."), OpenSettings);
        CleanupLibrary();
        _update = new UpdateFlow(_s, SaveSettingsQuietly, () => _recording, () => _app.Shutdown());
        _update.Cleanup();
        _ = _update.CheckSilentAsync();
        if (showMain) OpenLibrary();
#if DEBUG
        // test seam (Debug builds only): open Settings > Nâng cao right away so UI automation needs no mouse
        if (Environment.GetEnvironmentVariable("HEZB_OPEN_ADVANCED") == "1") { OpenSettings(); _main?.ShowSettings(Loc.T("Nâng cao")); }
        // HEZB_OPEN_SECTION=ocr opens Settings > Ảnh (OCR languages and translation)
        if (Environment.GetEnvironmentVariable("HEZB_OPEN_SECTION") == "image") { OpenSettings(); _main?.ShowSettings(Loc.T("Ảnh")); }
        DebugAutoRecord();
        DebugPdfTest();
        DebugUiShots();
#endif
        if (editPath is not null && File.Exists(editPath)) OpenEditor(editPath);
    }

    /// <summary>Second launch of the app, or the tray: bring up the main window.</summary>
    public void ShowMain() => OpenLibrary();

    /// <summary>A second "HezbClips.exe --edit file" handed its file over: open it in the editor of this running instance.</summary>
    public void EditFromOtherInstance(string imagePath) { if (File.Exists(imagePath)) OpenEditor(imagePath); else OpenLibrary(); }

    /// <summary>Last-resort handler for exceptions nobody caught (logged, shown, app keeps running).</summary>
    public void ReportUnhandled(Exception ex) => Report(Loc.T("Lỗi không mong muốn"), ex);

    void Report(string title, Exception ex)
    {
        try { Directory.CreateDirectory(_dataDir); File.AppendAllText(Path.Combine(_dataDir, "log.txt"), $"{DateTime.Now:s} {title}: {ex}{Environment.NewLine}"); }
        catch (Exception) { }
        _tray?.Balloon(title, ex.Message);
    }

    // ---- hotkeys ----

    void RegisterHotkeys(bool withPause = false)
    {
        _hotkeys!.UnregisterAll();
        _failures = _hotkeys.RegisterAll(new Dictionary<string, string>
        {
            ["RegionShot"] = _s.HotkeyRegionShot, ["FullShot"] = _s.HotkeyFullShot, ["Record"] = _s.HotkeyRecord,
            ["Gif"] = _s.HotkeyGif, ["Library"] = _s.HotkeyLibrary,
            ["CopyRegion"] = _s.HotkeyCopyRegion, ["WindowShot"] = _s.HotkeyWindowShot, ["DelayShot"] = _s.HotkeyDelayShot,
            ["PinShot"] = _s.HotkeyPinShot, ["Scroll"] = _s.HotkeyScroll,
            ["ColorPicker"] = _s.HotkeyColorPicker, ["Ruler"] = _s.HotkeyRuler,
        }.Concat(withPause ? new[] { KeyValuePair.Create("Pause", _s.HotkeyPause) } : Array.Empty<KeyValuePair<string, string>>())
         .ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    void OnHotkey(int id)
    {
        if (_hotkeys!.IdToName.TryGetValue(id, out var name))
            switch (name)
            {
                case "RegionShot": _ = RegionShotAsync(); break;
                case "FullShot": _ = FullShotAsync(); break;
                case "Record": _ = ToggleRecordAsync(); break;
                case "Gif": _ = ToggleRecordAsync(gif: true); break;
                case "Library": OpenLibrary(); break;
                case "CopyRegion": _ = CopyRegionShotAsync(); break;
                case "WindowShot": _ = WindowShotAsync(); break;
                case "DelayShot": _ = DelayShotAsync(); break;
                case "PinShot": _ = PinRegionShotAsync(); break;
                case "Scroll": _ = ScrollShotAsync(); break;
                case "ColorPicker": ToggleColorPicker(); break;
                case "Ruler": _ = RulerAsync(); break;
                case "Pause": TogglePause(); break;
            }
    }

    // ---- hardware / video init ----

    void DetectHardware(bool force)
    {
        var ffmpeg = _ffmpeg!;
        Task.Run(() =>
        {
            try
            {
                var encoders = HardwareProbes.FfmpegEncoders(ffmpeg);
                var enc = EncoderDetector.Pick(encoders);
                if (force) _hwStore.Clear();
                var profile = _hwStore.Load() ?? new HardwareProfiler(() => encoders,
                    () => HardwareProbes.Vulkan(_esrgan), () => HardwareProbes.BenchmarkFps(ffmpeg, enc)).Detect();
                _hwStore.Save(profile);
                _app.Dispatcher.Invoke(() => InitVideo(profile, enc));
            }
            catch (Exception ex) { _app.Dispatcher.Invoke(() => Report(Loc.T("Dò cấu hình lỗi"), ex)); }
        });
    }

    void InitVideo(HardwareProfile profile, VideoEncoder enc)
    {
        _profile = profile; _enc = enc;
        if (_recording) return; // keep the running recorder; new profile applies after restart
        _queue = new BackgroundUpscaleQueue(new FfmpegUpscaleRunner(profile, _ffmpeg!, _esrgan, enc));
        _queue.Progress += (_, p) => _app.Dispatcher.Invoke(() => _tray?.SetTooltip($"Hezb Clips — upscale {p:P0}"));
        _queue.Completed += (_, path) => _app.Dispatcher.Invoke(() =>
        {
            _tray?.SetTooltip("Hezb Clips");
            if (path.StartsWith(_s.OutputDir, StringComparison.OrdinalIgnoreCase))
                _tray?.Balloon(Loc.T("Upscale xong"), Path.GetFileName(path), () => Process.Start("explorer.exe", $"/select,\"{path}\""));
        });
        _queue.Failed += (_, ex) => _app.Dispatcher.Invoke(() =>
        {
            _tray?.SetTooltip("Hezb Clips");
            Report(Loc.T("Upscale lỗi"), ex);
        });
        _recorder = new VideoRecorder(new WgcFrameSource(), new AudioRecorder(new NAudioInputFactory()),
            () => new FfmpegProcess(_ffmpeg!), _queue, enc, _s);
#if DEBUG
        if (int.TryParse(Environment.GetEnvironmentVariable("HEZB_FORCE_LAG"), out var lag)) _recorder.DebugLagMs = lag; // test seam: stall the pump callback by this many ms
#endif
        _recorder.Finalized += path => _app.Dispatcher.Invoke(() => ShowPopup(path, true, null));
        _recorder.FinalizeFailed += (ex, dir) => _app.Dispatcher.Invoke(() =>
            _tray?.Balloon(Loc.T("Ghép video lỗi"), Loc.T("{0} (file tạm: {1})", ex.Message, dir)));
    }

    // ---- screenshots ----

    ScreenshotService Shots() => new(new WgcCaptureSource(), ImageResizer.CreateUpscaler(_profile, _esrgan), _s);

    enum ShotMode { Normal, CopyOnly, Pin }

    Task RegionShotAsync() => FrozenShotAsync(ShotMode.Normal);
    Task CopyRegionShotAsync() => FrozenShotAsync(ShotMode.CopyOnly);
    Task PinRegionShotAsync() => FrozenShotAsync(ShotMode.Pin);

    /// <summary>Region capture with the screen frozen: every monitor is captured first, the selector shows that still
    /// picture, and the chosen region is cut out of it — so menus, videos and animations stay exactly as they were.</summary>
    async Task FrozenShotAsync(ShotMode mode)
    {
        if (_busy || _recording) return;
        _busy = true;
        await HideMainAsync();
        Dictionary<System.Drawing.Rectangle, HezbClips.Core.Imaging.Raster>? shots = null;
        try
        {
            var (imgs, pics) = await Task.Run(FreezeScreens);
            shots = imgs;
            var r = await RegionSelector.SelectAsync(pics);
            if (r is null) return;
            var region = r.Value;
            // cut the region out of the frozen pictures (stitched when it spans several monitors)
            var cut = FrozenComposer.Compose(shots, region);
            string path;
            if (cut is not null) path = await Task.Run(() => Shots().SaveAsync(cut));
            else
            {
                await Task.Delay(150);
                path = await Task.Run(() => Shots().TakeRegionAsync(region));
            }
            AfterImage(path, mode, region);
        }
        catch (Exception ex) { Report(Loc.T("Lỗi chụp ảnh"), ex); }
        finally
        {
            if (shots is not null) foreach (var i in shots.Values) i.Dispose();
            _busy = false; RestoreMain();
        }
    }

    /// <summary>Capture every monitor once (physical pixels): the rasters for cutting regions out, and pictures for the overlays.</summary>
    static (Dictionary<System.Drawing.Rectangle, HezbClips.Core.Imaging.Raster>, Dictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>) FreezeScreens()
    {
        var src = new WgcCaptureSource();
        var d = new Dictionary<System.Drawing.Rectangle, HezbClips.Core.Imaging.Raster>();
        var b = new Dictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>();
        foreach (var sc in System.Windows.Forms.Screen.AllScreens)
        {
            try { var img = src.CaptureRegion(sc.Bounds); d[sc.Bounds] = img; b[sc.Bounds] = ToBitmap(img); }
            catch (Exception) { /* a screen we cannot capture just is not frozen */ }
        }
        return (d, b);
    }

    // ---- colour picker and ruler ----

    ColorPickerSession? _picker;

    void ToggleColorPicker()
    {
        if (_picker is not null) { _picker.Cancel(); return; } // the hotkey again cancels
        if (_busy) return;
        var fmt = _s.ColorFormat;
        _picker = new ColorPickerSession(_s.ColorFormat, OnColorPicked, f => fmt = f, () => { _picker = null; if (_s.ColorFormat != fmt) { _s.ColorFormat = fmt; _tray?.SetRecentColors(_s.RecentColors, fmt, CopyRecentColor); SaveSettingsQuietly(); } });
        try { _picker.Start(); }
        catch (Exception ex) { _picker = null; Report(Loc.T("Không bật được công cụ chọn màu"), ex); }
    }

    static bool CopyText(string text)
    {
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (Exception) { System.Threading.Thread.Sleep(50); } // clipboard held by another app
        }
        return false;
    }

    void OnColorPicked(Rgb c, ColorFormat fmt)
    {
        _s.ColorFormat = fmt;
        var text = ColorFormats.Format(c, fmt);
        _s.RecentColors = RecentColors.Add(_s.RecentColors, ColorFormats.Hex(c));
        SaveSettingsQuietly();
        _tray?.SetRecentColors(_s.RecentColors, fmt, CopyRecentColor);
        Toast.Show(CopyText(text) ? Loc.T("Đã copy {0}", text) : Loc.T("Không copy được vào clipboard"));
#if DEBUG
        DbgLogger?.Invoke($"picked {ColorFormats.Hex(c)} copied={text}");
#endif
    }

    void CopyRecentColor(string hex)
    {
        if (!ColorFormats.TryParse(hex, out var c)) return;
        var text = ColorFormats.Format(c, _s.ColorFormat);
        Toast.Show(CopyText(text) ? Loc.T("Đã copy {0}", text) : Loc.T("Không copy được vào clipboard"));
    }

    async Task RulerAsync()
    {
        if (_busy || _recording || _picker is not null) { DbgLogger?.Invoke($"ruler refused busy={_busy} rec={_recording}"); return; }
        DbgLogger?.Invoke("ruler start");
        _busy = true;
        await HideMainAsync();
        Dictionary<System.Drawing.Rectangle, HezbClips.Core.Imaging.Raster>? shots = null;
        try
        {
            var (imgs, pics) = await Task.Run(FreezeScreens);
            shots = imgs;
            await RulerOverlay.MeasureAsync(pics, text =>
            {
                Toast.Show(CopyText(text) ? Loc.T("Đã copy {0}", text) : Loc.T("Không copy được vào clipboard"));
#if DEBUG
                DbgLogger?.Invoke($"ruler {text}");
#endif
            });
        }
        catch (Exception ex) { Report(Loc.T("Lỗi thước đo"), ex); }
        finally
        {
            if (shots is not null) foreach (var i in shots.Values) i.Dispose();
            _busy = false; RestoreMain();
        }
    }

    static System.Windows.Media.Imaging.BitmapSource ToBitmap(HezbClips.Core.Imaging.Raster img)
    {
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(img.Width, img.Height, 96, 96,
            System.Windows.Media.PixelFormats.Pbgra32, null, img.Bitmap.GetPixels(), img.Stride * img.Height, img.Stride);
        bmp.Freeze();
        return bmp;
    }
    Task FullShotAsync() => ShotAsync(() => Task.FromResult<System.Drawing.Rectangle?>(CursorScreen()), ShotMode.Normal);

    Task WindowShotAsync() => ShotAsync(() =>
    {
        var r = WindowFinder.Foreground(OwnHandles());
        if (r is null) Toast.Show(Loc.T("Không xác định được cửa sổ đang làm việc"));
        return Task.FromResult(r);
    }, ShotMode.Normal);

    Task DelayShotAsync() => ShotAsync(async () =>
    {
        await Countdown.RunAsync(Math.Clamp(_s.DelaySeconds, 1, 30));
        return (System.Drawing.Rectangle?)CursorScreen();
    }, ShotMode.Normal);

    static System.Drawing.Rectangle CursorScreen() => System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;

    HashSet<IntPtr> OwnHandles()
    {
        var set = new HashSet<IntPtr>();
        foreach (Window w in _app.Windows) set.Add(new System.Windows.Interop.WindowInteropHelper(w).Handle);
        return set;
    }

    /// <summary>One capture flow: hide the main window, pick the area, capture, then copy / pin / open the editor.</summary>
    async Task ShotAsync(Func<Task<System.Drawing.Rectangle?>> pick, ShotMode mode)
    {
        if (_busy || _recording) return;
        _busy = true;
        await HideMainAsync();
        try
        {
            var r = await pick();
            if (r is null) return;
            await Task.Delay(150); // let overlays disappear before capturing
            var path = await Task.Run(() => Shots().TakeRegionAsync(r.Value));
            AfterImage(path, mode, r.Value);
        }
        catch (Exception ex) { Report(Loc.T("Lỗi chụp ảnh"), ex); }
        finally { _busy = false; RestoreMain(); }
    }

    /// <summary>Hide the main window while capturing so it never ends up in the shot.</summary>
    async Task HideMainAsync()
    {
        if (_main is { IsVisible: true }) { _restoreMain = true; _main.Hide(); await Task.Delay(250); }
    }

    void RestoreMain()
    {
        if (!_restoreMain || _bar is not null) return; // a pending record bar keeps the main window out of the region
        _restoreMain = false;
        if (_main is not null)
        {
            var front = ResultWindow();
            // with a fresh editor / popup on screen the main window comes back behind it, without taking focus
            if (front is not null) _main.ShowActivated = false;
            _main.Show(); _main.RefreshLibrary();
            _main.ShowActivated = true;
            if (front is not null) ShowResult(front);
        }
    }

    /// <summary>The editor or popup of the picture / clip just taken, when it is still open.</summary>
    Window? ResultWindow() => _editor is { IsVisible: true } ? _editor : _popup is { IsVisible: true } ? _popup : null;

    ImageEditorWindow? _editor; Window? _popup;

    /// <summary>Bring a window above everything else of this app and give it focus.</summary>
    static void Front(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Topmost = true; w.Topmost = false; w.Activate(); w.Focus();
    }

    /// <summary>Bring the new result window (editor / popup) to the top and slide the main window right behind it.</summary>
    void ShowResult(Window w)
    {
        Front(w);
        if (_main is { IsVisible: true } && !ReferenceEquals(_main, w))
        {
            const uint NOMOVE = 0x2, NOSIZE = 0x1, NOACTIVATE = 0x10;
            WinNative.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(_main).Handle, new System.Windows.Interop.WindowInteropHelper(w).Handle, 0, 0, 0, 0, NOMOVE | NOSIZE | NOACTIVATE);
        }
    }

    /// <summary>Captured image: copy / pin / open the editor (or the quick popup when the editor is turned off).</summary>
    void AfterImage(string path, ShotMode mode, System.Drawing.Rectangle region)
    {
        if (mode == ShotMode.CopyOnly || _s.AutoCopyAfterCapture)
            if (CopyImage(path)) Toast.Show(Loc.T("Đã copy ảnh vào clipboard"));
        if (mode == ShotMode.CopyOnly) return;
        if (mode == ShotMode.Pin)
        {
            try { PinWindow.FromFile(path, new System.Drawing.Point(region.X - 8, region.Y - 8)).Show(); }
            catch (Exception ex) { Report(Loc.T("Không ghim được ảnh"), ex); }
            return;
        }
        if (_s.OpenEditorAfterCapture) OpenEditor(path); else ShowPopup(path, false, null);
    }

    static bool CopyImage(string path)
    {
        System.Windows.Media.Imaging.BitmapSource? bmp = null;
        try
        {
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit(); b.UriSource = new Uri(path); b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
            bmp = b;
        }
        catch (Exception)
        {
            // WebP and other formats WPF cannot decode: go through Skia
            try { using var img = HezbClips.Core.Imaging.Raster.Load(path); bmp = ToBitmap(img); }
            catch (Exception) { return false; }
        }
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.SetImage(bmp); return true; }
            catch (Exception) { System.Threading.Thread.Sleep(50); } // clipboard held by another app
        }
        return false;
    }

    // ---- recording ----

    RegionFocusOverlay? _focus;

    void CloseFocus() { _focus?.Close(); _focus = null; }

    async Task ToggleRecordAsync(bool gif = false)
    {
        if (_recording) { await StopRecordingAsync(); return; }
        if (_bar is not null) { _bar.Close(); _bar = null; CloseFocus(); RestoreMain(); return; } // hotkey again cancels the pending record bar
        if (_busy) return;
        if (_recorder is null)
        {
            _tray?.Balloon("Hezb Clips", _ffmpeg is null ? Loc.T("Chưa có ffmpeg nên chưa quay được.") : Loc.T("Đang dò cấu hình máy, thử lại sau vài giây."));
            return;
        }
        _busy = true;
        await HideMainAsync();
        var barShown = false;
        try
        {
            var sel = await RegionSelector.SelectRegionOrWindowAsync();
            if (sel is null) return;
            WindowTarget? win = null;
            System.Drawing.Rectangle rec;
            if (sel.Window is { } pw)
            {
                // window mode: the output size is fixed now, from what Windows Graphics Capture reports for this window
                try { var (ww, wh) = WgcWindowFrameSource.QuerySize(pw.Hwnd); win = new WindowTarget(pw, ww, wh); }
                catch (Exception ex) { DbgLogger?.Invoke("window pick failed: " + ex.Message); Toast.Show(Loc.T("Không quay được cửa sổ này")); return; }
                rec = new System.Drawing.Rectangle(pw.Bounds.X, pw.Bounds.Y, win.W, win.H); // only used to place the record bar
            }
            else
            {
                var picked = sel.Region!.Value;
                // the frame source captures one screen: record only the part on that screen, with even sizes for the encoder
                var mon = System.Windows.Forms.Screen.FromRectangle(picked).Bounds;
                rec = System.Drawing.Rectangle.Intersect(picked, mon);
                rec = new System.Drawing.Rectangle(rec.X, rec.Y, rec.Width & ~1, rec.Height & ~1);
                if (rec.Width < 16 || rec.Height < 16) return;
                // grey out everything outside the chosen region and outline it, until the recording ends
                _focus = RegionFocusOverlay.Show(rec);
            }
            var bar = new RecordControlBar(rec, _s, win?.Pick.Title is { } t ? (t.Length > 0 ? t : win.Pick.Hwnd.ToString()) : null);
            _bar = bar;
            if (gif) bar.PresetGif();
            bar.RecordClicked += c => StartRecording(rec, c, win);
            bar.StopClicked += () => _ = StopRecordingAsync();
            bar.PauseToggled += p => ApplyPause(p);
            bar.Cancelled += () => bar.Close();
            // however the bar gets closed (Hủy, Alt+F4): cancel, or stop a running recording
            bar.Closed += (_, _) =>
            {
                if (_bar != bar) return;
                _bar = null;
                _countCts?.Cancel(); // closed during the countdown: nothing starts
                if (_recording) _ = StopRecordingAsync();
                else { CloseFocus(); RestoreMain(); }
            };
            bar.Show();
            barShown = true;
        }
        finally { _busy = false; if (!barShown) { CloseFocus(); RestoreMain(); } } // with the bar up, main stays hidden until stop/cancel
    }

    /// <summary>A window picked for window recording and the fixed output size its video gets.</summary>
    sealed record WindowTarget(WindowFinder.WindowPick Pick, int W, int H);

    WgcWindowFrameSource? _winSource;
    WindowWatcher? _winWatch;
    bool _winGone;

    bool _gifMode;
    System.Windows.Threading.DispatcherTimer? _gifLimit;

    CancellationTokenSource? _countCts;

    /// <summary>Record clicked: after the optional 3-2-1 (during which the audio devices warm up), start recording.</summary>
    async void StartRecording(System.Drawing.Rectangle region, RecordChoices c, WindowTarget? win = null)
    {
        try
        {
            // remember what the user picked for next time
            _s.AutoStopMinutes = c.AutoStopMinutes; _s.IdlePauseSeconds = c.IdlePauseSeconds; _s.GifFps = c.GifFps; _s.GifWidth = c.GifWidth; _s.ShowClicks = c.Clicks; _s.ShowKeys = c.Keys; _s.Webcam = c.Webcam; _s.WebcamShape = c.Cam.Shape; _s.WebcamCorner = c.Cam.Corner; _s.WebcamSize = c.Cam.Size;
            if (!c.Gif) { _s.VideoQuality = c.Quality; _s.CaptureSystemAudio = c.Audio.HasFlag(AudioSources.System); _s.CaptureMicrophone = c.Audio.HasFlag(AudioSources.Microphone); }
            if (win is not null) _s.WindowShowCursor = c.WindowCursor;
            try { _store.Save(_s); } catch (Exception) { /* not worth failing the recording over */ }

            // window recording: the frame source is made per recording; its output size is the window's size (position ignored)
            IVideoFrameSource? src = null;
            var reqRegion = region;
            if (win is not null)
            {
                _winSource = new WgcWindowFrameSource(win.Pick.Hwnd, c.WindowCursor) { Log = DbgLogger };
                src = _winSource; reqRegion = new System.Drawing.Rectangle(0, 0, win.W, win.H);
            }

            // GIF: native-size capture at the chosen fps, no audio, no upscale; converted to .gif on stop and capped at 60 s.
            var req = c.Gif
                ? new RecordRequest(reqRegion, c.GifFps, AudioSources.None, ExportQuality.P1080, RecordMode.Background, SkipUpscale: true, Source: src)
                : new RecordRequest(reqRegion, _s.Fps, c.Audio, c.Quality, ModeSelector.Choose(_profile, c.Quality, _s.VideoMode), Source: src);
            var seconds = Math.Clamp(_s.RecordCountdownSeconds, 0, 30);
            if (seconds > 0)
            {
                _recorder!.PrepareAudio(req.Audio); // the devices need about a second to start: do it while counting down
                var cts = _countCts = new CancellationTokenSource();
                var begun = false;
                // the recorder needs ~0.4 s to get going: start it just before "0" so the first frame is there when the countdown ends
                var finished = await Countdown.RunAsync(seconds, Loc.T("Chuẩn bị để quay…"), cts.Token, leadMs: 400, onLead: () => { begun = true; BeginRecording(region, c, req, win); });
                if (_countCts == cts) _countCts = null;
                if (!finished && !begun) _recorder.DiscardAudio();
                return;
            }
            BeginRecording(region, c, req, win);
        }
        catch (Exception ex)
        {
            Report(Loc.T("Không bắt đầu quay được"), ex);
            _winSource = null;
            _recorder?.DiscardAudio(); _bar?.Close(); _bar = null; CloseFocus(); RestoreMain();
        }
    }

    void BeginRecording(System.Drawing.Rectangle region, RecordChoices c, RecordRequest req, WindowTarget? win = null)
    {
        try
        {
            _recorder!.Start(req);
            _gifMode = c.Gif;
            if (c.Gif)
            {
                _gifLimit = new System.Windows.Threading.DispatcherTimer { Interval = FfmpegCommandBuilder.GifMaxDuration };
                _gifLimit.Tick += (_, _) => { _gifLimit?.Stop(); _ = StopRecordingAsync(); };
                _gifLimit.Start();
                _gifStarted = DateTime.UtcNow;
            }
            _recording = true; _healthToasted = false;
            _bar?.MarkStarted();
            RegisterHotkeys(withPause: true); // the pause hotkey only exists while recording
            _focus?.SetState(recording: true);
            if (win is null) StartEffects(region, c); // window mode: these overlays are not part of the captured window
            else StartWindowWatch(win);
            _tray?.SetRecording(true);
            _monitor?.Dispose();
            _monitor = new RecordingMonitor(_s, _recorder, _tray, req.Region.Width & ~1, req.Region.Height & ~1, watch: !c.Gif,
                (pause, auto) => ApplyPause(pause, auto), () => _ = StopRecordingAsync(),
                n => Toast.Show(Loc.T("Sẽ tự dừng sau {0} giây", n)), OnHealth, DbgLogger);
            _quality = c.Quality;
        }
        catch (Exception ex)
        {
            Report(Loc.T("Không bắt đầu quay được"), ex);
            _winSource = null;
            _bar?.Close(); _bar = null; CloseFocus(); RestoreMain();
        }
    }

    /// <summary>Window recording: watch for minimise / restore / close. A destroyed window stops the recording through the normal path.</summary>
    void StartWindowWatch(WindowTarget win)
    {
        _winGone = false;
        _winWatch?.Dispose();
        var w = new WindowWatcher(win.Pick.Hwnd);
        _winWatch = w;
        w.Minimised += () => { DbgLogger?.Invoke("window minimised"); Toast.Show(Loc.T("Cửa sổ đang thu nhỏ: video giữ khung hình cuối")); };
        w.Restored += () => DbgLogger?.Invoke("window restored");
        w.Destroyed += OnWindowGone;
        if (_winSource is { } src)
        {
            src.Closed += () => _app.Dispatcher.BeginInvoke(OnWindowGone);
            src.ContentResized += (cw, ch) => DbgLogger?.Invoke($"window content resized {cw}x{ch}");
        }
    }

    async void OnWindowGone()
    {
        if (!_recording || _winGone) return;
        _winGone = true;
        DbgLogger?.Invoke("window gone: stopping");
        await StopRecordingAsync();
        Toast.Show(Loc.T("Cửa sổ đã đóng, đã lưu video"));
    }

    bool _healthToasted;

    /// <summary>The recording health changed for the first time at this level: log it, and warn once per recording.</summary>
    void OnHealth(HezbClips.Core.Recording.HealthLevel level)
    {
        DbgLogger?.Invoke($"health {level} late={_recorder?.Health.LateRatio:P0} lag={_recorder?.Health.Lag.TotalMilliseconds:F0}ms");
        try { Directory.CreateDirectory(_dataDir); File.AppendAllText(Path.Combine(_dataDir, "log.txt"), $"{DateTime.Now:s} recording health: {level}{Environment.NewLine}"); } catch (Exception) { }
        if (!_recording || !_s.WarnWhenOverloaded || _healthToasted) return;
        _healthToasted = true;
        var fps = _gifMode ? _s.GifFps : _s.Fps;
        var tip = HezbClips.Core.Recording.PerformanceAdvice.Suggest(_gifMode ? ExportQuality.P1080 : _quality, fps, _effects is not null);
        Toast.Show(Loc.T("Máy đang không theo kịp. Lần sau hãy quay ở {0}", tip));
    }

    // log sink for the debug-only test seams (null in Release builds)
    Action<string>? DbgLogger =>
#if DEBUG
        _dbgLog;
#else
        null;
#endif

    DateTime _gifStarted;
    TimeSpan _gifLeft;

    /// <summary>Pause or resume (bar button or hotkey): the paused stretch is left out of the video and audio,
    /// and the 60 s GIF limit stops counting too.</summary>
    void ApplyPause(bool pause, bool auto = false)
    {
        if (!_recording || _recorder is null) return;
        if (pause != _recorder.IsPaused)
        {
            if (pause) _recorder.Pause(); else _recorder.Resume();
            if (_gifLimit is not null)
            {
                if (pause) { _gifLeft = _gifLimit.Interval - (DateTime.UtcNow - _gifStarted); _gifLimit.Stop(); }
                else
                {
                    _gifLimit.Interval = _gifLeft > TimeSpan.Zero ? _gifLeft : TimeSpan.FromMilliseconds(1);
                    _gifStarted = DateTime.UtcNow; _gifLimit.Start();
                }
            }
        }
        _bar?.SetPaused(pause);
        _bar?.SetAutoPaused(auto && pause);
        _focus?.SetState(recording: true, paused: pause);
    }

    void TogglePause()
    {
        if (_recording && _recorder is not null) ApplyPause(!_recorder.IsPaused);
    }

    ExportQuality _quality;

    async Task StopRecordingAsync()
    {
        if (!_recording) return;
        _recording = false;
        _busy = true; // no new capture/recording until this one is fully written
        RegisterHotkeys();
        _gifLimit?.Stop(); _gifLimit = null;
        var wasGif = _gifMode; _gifMode = false;
        _tray?.SetRecording(false);
        _monitor?.Dispose(); _monitor = null;
        _winWatch?.Dispose(); _winWatch = null;
        StopEffects();
        _bar?.Close(); _bar = null; CloseFocus();
        try
        {
            var r = await Task.Run(() => _recorder!.StopAsync());
            if (wasGif)
            {
                var gifPath = await Task.Run(() => ConvertToGif(r.FinalPath));
                if (gifPath is not null) ShowPopup(gifPath, false, Loc.T("GIF {0} fps, tối đa 60 giây.", _s.GifFps));
                else _tray?.Balloon("Hezb Clips", Loc.T("Không tạo được GIF. Video gốc vẫn được giữ: ") + Path.GetFileName(r.FinalPath));
                return;
            }
            var notes = new List<string>(r.Warnings);
            var lagged = _recorder!.Health.OverloadedTime;
            if (_s.WarnWhenOverloaded && lagged > TimeSpan.Zero)
                notes.Add(Loc.T("Video có thể bị khựng vì máy quá tải ({0} giây)", Math.Max(1, (int)Math.Round(lagged.TotalSeconds))));
            if (r.PendingUpscaleJob is not null && File.Exists(r.FinalPath))
                notes.Add(Loc.T("Đang upscale lên {0}p ở nền; file mới sẽ có tên *_{0}p.mp4.", (int)_quality));
            if (File.Exists(r.FinalPath)) ShowPopup(r.FinalPath, true, notes.Count > 0 ? string.Join(" ", notes) : null);
            else _tray?.Balloon("Hezb Clips", Loc.T("Đang ghép video (upscale phần cuối ở nền). Sẽ báo khi xong."));
        }
        catch (Exception ex) { Report(Loc.T("Lỗi khi dừng quay"), ex); }
        finally { _busy = false; _winSource = null; RestoreMain(); }
    }

    // effects drawn on screen during recording (click ripples, key badges, webcam) — filled in by RecordingEffects
    RecordingEffects? _effects;

    void StartEffects(System.Drawing.Rectangle region, RecordChoices c)
    {
        if (!(c.Clicks || c.Keys || c.Webcam)) return;
        try
        {
            _effects = new RecordingEffects(region, c.Clicks, c.Keys, c.Webcam, c.Cam, msg => Toast.Show(msg));
            _effects.Start();
        }
        catch (Exception ex) { Report(Loc.T("Không bật được hiệu ứng khi quay"), ex); }
    }

    void StopEffects() { _effects?.Dispose(); _effects = null; }

    // ---- popup / trim / settings ----

    void ShowPopup(string path, bool video, string? note)
    {
        var popup = new PostCapturePopup(path, video, note, TrimVideo, OpenEditor, AddToPdfCart);
        _popup = popup;
        popup.Show(); ShowResult(popup);
    }

    // ---- PDF cart: images collected from the popup, turned into one PDF from the tray (in memory only) ----

    readonly List<string> _pdfCart = new();

    bool AddToPdfCart(string path)
    {
        if (!File.Exists(path)) return false;
        if (!_pdfCart.Contains(path, StringComparer.OrdinalIgnoreCase)) _pdfCart.Add(path);
        _tray?.SetPdfCart(_pdfCart.Count, MakePdfFromCart, ClearPdfCart);
        Toast.Show(Loc.T("Đã thêm vào PDF ({0} ảnh)", _pdfCart.Count));
        return true;
    }

    void ClearPdfCart() { _pdfCart.Clear(); _tray?.SetPdfCart(0, MakePdfFromCart, ClearPdfCart); }

    void MakePdfFromCart()
    {
        var files = _pdfCart.Where(File.Exists).ToList();
        if (files.Count == 0) { ClearPdfCart(); return; }
        PdfExportWindow.Show(null, files, _s.OutputDir);
    }

    string? ConvertToGif(string mp4)
    {
        if (_ffmpeg is null || !File.Exists(mp4)) return null;
        var gif = Path.ChangeExtension(mp4, ".gif");
        try
        {
            var p = new FfmpegProcess(_ffmpeg);
            p.Start(FfmpegCommandBuilder.GifArgs(mp4, gif, _s.GifFps, _s.GifWidth));
            if (p.ExitAsync().GetAwaiter().GetResult() != 0 || !File.Exists(gif)) return null;
            File.Delete(mp4);
            return gif;
        }
        catch (Exception ex) { _app.Dispatcher.Invoke(() => Report(Loc.T("Tạo GIF lỗi"), ex)); return null; }
    }

    void OpenLibrary() => OpenMain(settings: false);

    void OpenSettings() => OpenMain(settings: true);

    /// <summary>Show the single main window (library, or the settings sections when asked).</summary>
    void OpenMain(bool settings)
    {
        if (_main is null)
        {
            _main = new MainWindow(_s, _ffmpeg, _dataDir, _failures, new MainActions(
                Region: () => _ = RegionShotAsync(), Full: () => _ = FullShotAsync(),
                Window: () => _ = WindowShotAsync(), Delay: () => _ = DelayShotAsync(), CopyRegion: () => _ = CopyRegionShotAsync(),
                Pin: () => _ = PinRegionShotAsync(), Scroll: () => _ = ScrollShotAsync(), PinFile: PinFile,
                Picker: ToggleColorPicker, Ruler: () => _ = RulerAsync(),
                Record: () => _ = ToggleRecordAsync(), Gif: () => _ = ToggleRecordAsync(gif: true),
                Edit: OpenEditor, Save: OnSettingsSaved,
                Redetect: () => { if (_ffmpeg is not null) DetectHardware(force: true); },
                Theme: ThemeManager.Apply),
                advanced: (st, onApply) => AdvancedPage.Build(st, onApply, new AdvancedHost(
                    EsrganPath: () => _esrgan, InstallEsrgan: InstallEsrganAsync, Update: _update!,
                    BridgeStatus: () => _bridge?.Status ?? Loc.T("Đang tắt"), ExtensionDir: Path.Combine(AppContext.BaseDirectory, "browser-extension"))),
                settingsOpened: () => _ = _update!.CheckSilentAsync(HezbClips.Core.Tools.UpdatePolicy.SettingsInterval));
            _main.Closed += (_, _) => _main = null;
        }
        if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        if (settings) _main.ShowSettings(); else _main.ShowLibrary();
        _main.Topmost = true; _main.Topmost = false; // win the foreground race when called from the tray
        _main.Activate(); _main.Focus();
    }

    // ---- browser extension bridge: full-page screenshots without scrolling ----

    BrowserBridge? _bridge;

    void ApplyBridge()
    {
        if (_bridge is null) return;
        if (_s.BrowserBridgeEnabled) { if (!_bridge.Start()) _tray?.Balloon(Loc.T("Chụp cả trang"), _bridge.Status); }
        else _bridge.Stop();
    }

    /// <summary>A finished full-page image arrived from the extension (worker thread): save it and open it like any capture.</summary>
    void OnBrowserPage(HezbClips.Core.Imaging.Raster img, string title)
    {
        try
        {
            string path;
            using (img)
            {
                Directory.CreateDirectory(_s.OutputDir);
                path = HezbClips.Core.Output.FileNamer.Next(_s.OutputDir, "Page", "png", DateTime.Now, File.Exists);
                img.SavePng(path);
                var (w, h) = (img.Width, img.Height);
                _app.Dispatcher.BeginInvoke(() => Toast.Show(Loc.T("Đã nhận ảnh cả trang {0} × {1} px", w, h) + (title.Length > 0 ? $" — {title}" : "")));
            }
            _app.Dispatcher.BeginInvoke(() =>
            {
                _main?.RefreshLibrary();
                AfterImage(path, ShotMode.Normal, System.Drawing.Rectangle.Empty);
            });
        }
        catch (Exception ex) { _app.Dispatcher.BeginInvoke(() => Report(Loc.T("Không lưu được ảnh cả trang"), ex)); }
    }

    // ---- optional tools and updates ----

    readonly System.Net.Http.HttpClient _http = NewHttp();

    static System.Net.Http.HttpClient NewHttp()
    {
        var c = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("HezbClips");
        return c;
    }

    async Task InstallEsrganAsync(IProgress<double> progress)
    {
        var exe = await new HezbClips.Core.Tools.ToolInstaller(_http).InstallRealEsrganAsync(Path.Combine(_dataDir, "tools"), progress);
        _esrgan = exe;
        if (_ffmpeg is not null) DetectHardware(force: true); // re-probe: Vulkan now testable, upscaler picked up
    }

    UpdateFlow? _update;

    void SaveSettingsQuietly() { try { _store.Save(_s); } catch (Exception) { } }

    bool _scrolling, _scrollCancel;

    /// <summary>Pick the scrollable area, then scroll it with the mouse wheel and stitch the frames into one tall image.</summary>
    async Task ScrollShotAsync()
    {
        if (_scrolling) { _scrollCancel = true; return; } // pressing the hotkey again stops early
        if (_busy || _recording) return;
        _busy = true;
        await HideMainAsync();
        try
        {
            var r = await RegionSelector.SelectAsync();
            if (r is null) return;
            _scrolling = true; _scrollCancel = false;
            Toast.Show(Loc.T("Đang cuộn và chụp… đừng di chuột. Bấm lại phím tắt để dừng."));
            await Task.Delay(500);
            var path = await Task.Run(() => CaptureScrolling(r.Value));
            if (path is not null) AfterImage(path, ShotMode.Normal, r.Value);
        }
        catch (Exception ex) { Report(Loc.T("Lỗi chụp cuộn trang"), ex); }
        finally { _scrolling = false; _busy = false; RestoreMain(); }
    }

    string? CaptureScrolling(System.Drawing.Rectangle region)
    {
        var src = new WgcCaptureSource();
        var cursor = System.Windows.Forms.Cursor.Position;
        // browsers scroll about 100 DIP per wheel notch: aim for ~40 % of the region per step so frames overlap well
        var scale = WinNative.MonitorScale(region.X + region.Width / 2, region.Y + region.Height / 2);
        var notches = Math.Clamp((int)Math.Round(region.Height * 0.4 / (100.0 * scale)), 1, 10);
        try
        {
            var (result, steps, reason) = ScrollCapture.Run(
                capture: () => src.CaptureRegion(region),
                scroll: n => WinNative.ScrollDown(region.X + region.Width / 2, region.Y + region.Height / 2, n),
                notches: notches, cancelled: () => _scrollCancel, sleep: ms => System.Threading.Thread.Sleep(ms),
                scrollFallback: WinNative.PageDown);
            using (result)
            {
                Directory.CreateDirectory(_s.OutputDir);
                var path = HezbClips.Core.Output.FileNamer.Next(_s.OutputDir, "Scroll", "png", DateTime.Now, File.Exists);
                result.SavePng(path);
                _app.Dispatcher.BeginInvoke(() => Toast.Show(reason == Loc.T("trang không cuộn")
                    ? Loc.T("Vùng này không cuộn được. Hãy chọn vùng nội dung của trang (không gồm thanh địa chỉ) rồi thử lại.")
                    : Loc.T("Đã chụp {0} px ({1})", result.Height, reason)));
                return path;
            }
        }
        finally { System.Windows.Forms.Cursor.Position = cursor; }
    }

    void CleanupLibrary()
    {
        if (_s.LibraryRetentionDays <= 0) return;
        var dir = _s.OutputDir; var days = _s.LibraryRetentionDays;
        Task.Run(() =>
        {
            try
            {
                var meta = new HezbClips.Core.Output.LibraryMetaStore(Path.Combine(_dataDir, "library.json"));
                var old = HezbClips.Core.Output.LibraryCleaner.FindExpired(HezbClips.Core.Output.LibraryScanner.Scan(dir), meta, days, DateTime.Now);
                var n = 0;
                foreach (var item in old)
                {
                    try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); n++; }
                    catch (Exception) { /* in use or already gone */ }
                }
                if (n > 0) _app.Dispatcher.Invoke(() => _tray?.Balloon("Hezb Clips", Loc.T("Đã chuyển {0} file cũ hơn {1} ngày vào thùng rác.", n, days)));
            }
            catch (Exception ex) { _app.Dispatcher.Invoke(() => Report(Loc.T("Dọn thư viện lỗi"), ex)); }
        });
    }

    void PinFile(string path)
    {
        try { PinWindow.FromFile(path).Show(); }
        catch (Exception ex) { Report(Loc.T("Không ghim được ảnh"), ex); }
    }

    void OpenEditor(string imagePath)
    {
        try
        {
            var w = new ImageEditorWindow(imagePath, _s.EditorKeys, _s.AutoCopyAfterCapture, new EditorServices(_s, SaveSettingsQuietly));
            _editor = w;
            w.Show(); ShowResult(w);
        }
        catch (Exception ex) { Report(Loc.T("Không mở được trình chỉnh sửa"), ex); }
    }

    async Task<string?> TrimVideo(string path, TimeSpan from, TimeSpan to)
    {
        if (_ffmpeg is null) return null;
        var stem = Path.ChangeExtension(path, null) + "_trim";
        var output = stem + ".mp4";
        for (int i = 1; File.Exists(output); i++) output = $"{stem}_{i}.mp4"; // never overwrite an earlier trim
        try
        {
            var p = new FfmpegProcess(_ffmpeg);
            p.Start(TrimService.BuildArgs(path, output, from, to, _enc));
            return await p.ExitAsync() == 0 ? output : null; // re-encode runs without freezing the UI
        }
        catch (Exception ex) { Report(Loc.T("Cắt video lỗi"), ex); return null; }
    }

    void OnSettingsSaved(AppSettings s)
    {
        try { _store.Save(_s); }
        catch (Exception ex) { Report(Loc.T("Không lưu được cài đặt"), ex); }
        Loc.SetLanguage(Loc.Resolve(_s.Language)); // windows opened from now on use it
        RegisterHotkeys(withPause: _recording); // saving settings mid-recording must not drop the pause hotkey
        ApplyBridge();
        _main?.SetFolder(_s.OutputDir);
        _main?.UpdateHotkeys(_s);
        if (_failures.Count > 0)
            _tray?.Balloon(Loc.T("Phím tắt bị chiếm"), string.Join(", ", _failures.Select(f => f.Combo)));
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (_s.StartWithWindows) key?.SetValue("HezbClips", $"\"{Environment.ProcessPath}\" --tray");
            else key?.DeleteValue("HezbClips", throwOnMissingValue: false);
        }
        catch (Exception) { /* registry blocked: ignore */ }
    }

#if DEBUG
    // ---- test seam (Debug builds only; Release contains none of this) ----
    // HEZB_AUTOREC="x,y,w,h,seconds" records that screen region right away with the saved choices and stops after <seconds>.
    // HEZB_LOG=<file> receives the watchdog events and the tray icon / tooltip each second. HEZB_AUTOSTOP_MIN / HEZB_IDLE_SEC override
    // the two timers for this run; HEZB_FLIP_AT=<s> flips a small window inside the region at that second (a screen change).
    Action<string>? _dbgLog;

    void DebugAutoRecord()
    {
        var spec = Environment.GetEnvironmentVariable("HEZB_AUTOREC");
        var logPath = Environment.GetEnvironmentVariable("HEZB_LOG");
        var t0 = Stopwatch.StartNew();
        if (!string.IsNullOrEmpty(logPath))
            _dbgLog = m => { try { File.AppendAllText(logPath, $"{t0.Elapsed.TotalSeconds,7:F2}s {m}{Environment.NewLine}"); } catch (Exception) { } };
        ColorPickerSession.DebugLog = _dbgLog; // the picker logs the sampled pixel and loupe position (HEZB_LOG)
        if (Environment.GetEnvironmentVariable("HEZB_AUTOREC_WINDOW") is { Length: > 0 } wspec) { DebugAutoRecordWindow(wspec); return; }
        if (string.IsNullOrWhiteSpace(spec)) return;
        var p = spec.Split(',').Select(v => int.Parse(v.Trim())).ToArray();
        var region = new System.Drawing.Rectangle(p[0], p[1], p[2] & ~1, p[3] & ~1);
        int seconds = p[4];
        _s.RecordCountdownSeconds = 0;
        if (int.TryParse(Environment.GetEnvironmentVariable("HEZB_AUTOSTOP_MIN"), out var am)) _s.AutoStopMinutes = am;
        if (int.TryParse(Environment.GetEnvironmentVariable("HEZB_IDLE_SEC"), out var isec)) _s.IdlePauseSeconds = isec;
        var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        wait.Tick += (_, _) =>
        {
            if (_recorder is null) return; // hardware detection still running
            wait.Stop();
            if (Environment.GetEnvironmentVariable("HEZB_ICON_DIR") is { Length: > 0 } iconDir) _tray?.DebugDumpIcons(iconDir);
            _dbgLog?.Invoke($"autorec start {region} autostop={_s.AutoStopMinutes}min idle={_s.IdlePauseSeconds}s");
            var c = new RecordChoices(AudioSources.System, _s.VideoQuality, false, _s.GifFps, _s.GifWidth, false, false, false,
                new HezbClips.Core.Settings.WebcamLayout(_s.WebcamShape, _s.WebcamCorner, _s.WebcamSize), _s.AutoStopMinutes, _s.IdlePauseSeconds);
            StartRecording(region, c);
            if (int.TryParse(Environment.GetEnvironmentVariable("HEZB_FLIP_AT"), out var flip))
                _ = Task.Delay(TimeSpan.FromSeconds(flip + _s.RecordCountdownSeconds)).ContinueWith(_ => _app.Dispatcher.Invoke(() => DebugFlipWindow(region)));
            _ = Task.Delay(TimeSpan.FromSeconds(seconds + _s.RecordCountdownSeconds)).ContinueWith(_ => _app.Dispatcher.Invoke(async () =>
            {
                if (_recording) { _dbgLog?.Invoke("autorec timeout stop"); await StopRecordingAsync(); }
                _dbgLog?.Invoke("autorec done; exit");
                _app.Shutdown();
            }));
        };
        wait.Start();
    }

    // HEZB_AUTOREC_WINDOW="<title substring>,<seconds>[,cursor0|cursor1]": records that window right away (no UI) and stops after <seconds>;
    // the source and the window watcher log their events (found, size, resize, minimise, closed) to HEZB_LOG.
    void DebugAutoRecordWindow(string spec)
    {
        var parts = spec.Split(',').Select(v => v.Trim()).ToList();
        var cursor = true;
        if (parts.Count > 2 && parts[^1].StartsWith("cursor", StringComparison.OrdinalIgnoreCase)) { cursor = parts[^1].EndsWith('1'); parts.RemoveAt(parts.Count - 1); }
        var seconds = int.Parse(parts[^1]); parts.RemoveAt(parts.Count - 1);
        var title = string.Join(",", parts);
        _s.RecordCountdownSeconds = 0;
        var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        wait.Tick += (_, _) =>
        {
            if (_recorder is null) return; // hardware detection still running
            wait.Stop();
            var pick = WindowFinder.FindByTitle(title);
            if (pick is null) { _dbgLog?.Invoke($"autorec-window: no window matching '{title}'"); _app.Shutdown(); return; }
            var (w, h) = WgcWindowFrameSource.QuerySize(pick.Hwnd);
            _dbgLog?.Invoke($"autorec-window: found hwnd={pick.Hwnd} title='{pick.Title}' bounds={pick.Bounds} output={w}x{h} cursor={cursor}");
            var win = new WindowTarget(pick, w, h);
            var c = new RecordChoices(AudioSources.System, _s.VideoQuality, false, _s.GifFps, _s.GifWidth, false, false, false,
                new HezbClips.Core.Settings.WebcamLayout(_s.WebcamShape, _s.WebcamCorner, _s.WebcamSize), 0, 0, cursor);
            StartRecording(pick.Bounds, c, win);
            _ = Task.Delay(TimeSpan.FromSeconds(seconds)).ContinueWith(_ => _app.Dispatcher.Invoke(async () =>
            {
                if (_recording) { _dbgLog?.Invoke("autorec-window timeout stop"); await StopRecordingAsync(); }
                _dbgLog?.Invoke("autorec done; exit");
                _app.Shutdown();
            }));
        };
        wait.Start();
    }

    // HEZB_UI_SHOTS="<dir>": renders the window-mode UI to PNG files without any input (works on a locked screen): the record bar for a
    // window, the selector in region mode, then in window mode with <HEZB_UI_HOVER="x,y"> hovered. Logs to HEZB_LOG, then exits.
    void DebugUiShots()
    {
        var dir = Environment.GetEnvironmentVariable("HEZB_UI_SHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var hv = (Environment.GetEnvironmentVariable("HEZB_UI_HOVER") ?? "400,300").Split(',').Select(int.Parse).ToArray();
        _app.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                var bar = new RecordControlBar(new System.Drawing.Rectangle(300, 300, 640, 432), _s, "HezbClipsWindowTarget - a deliberately very long window title that must be ellipsised on the record bar");
                bar.Show(); await Task.Delay(800);
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)bar.ActualWidth, (int)bar.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(bar);
                SavePng(rtb, Path.Combine(dir, "bar-window.png")); bar.Close();
                _ = RegionSelector.SelectRegionOrWindowAsync(); await Task.Delay(800);
                RegionSelector.DebugSnapshot(Path.Combine(dir, "selector-region.png"), false);
                RegionSelector.DebugDrive(true, new System.Drawing.Point(hv[0], hv[1])); await Task.Delay(400);
                RegionSelector.DebugSnapshot(Path.Combine(dir, "selector-window.png"), true);
                _dbgLog?.Invoke("ui shots done");
            }
            catch (Exception ex) { _dbgLog?.Invoke("ui shots failed: " + ex); }
            _app.Shutdown();
        });
    }

    static void SavePng(System.Windows.Media.Imaging.BitmapSource bmp, string path)
    {
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(path); enc.Save(f);
    }

    // HEZB_PDF_TEST="a.png;b.png|out.pdf": makes a PDF (A4, 10 mm margin, page numbers) from those images right at start and logs the result to HEZB_LOG.
    void DebugPdfTest()
    {
        var spec = Environment.GetEnvironmentVariable("HEZB_PDF_TEST");
        if (string.IsNullOrWhiteSpace(spec) || spec.Split('|') is not { Length: 2 } parts) return;
        try
        {
            var res = HezbClips.Core.Documents.PdfExporter.Export(parts[0].Split(';', StringSplitOptions.RemoveEmptyEntries), parts[1],
                new HezbClips.Core.Documents.PdfOptions(HezbClips.Core.Documents.PdfPageSize.A4, 10, 80, true, "Hezb test"));
            _dbgLog?.Invoke($"pdf test: {res.Pages} pages, {new FileInfo(res.Path).Length} bytes, skipped {res.Skipped.Count} -> {res.Path}");
        }
        catch (Exception ex) { _dbgLog?.Invoke("pdf test failed: " + ex.Message); }
    }

    void DebugFlipWindow(System.Drawing.Rectangle region)
    {
        var w = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Width = Math.Min(400, region.Width / 2), Height = Math.Min(300, region.Height / 2),
            Left = region.X + 10, Top = region.Y + 10, Background = System.Windows.Media.Brushes.White };
        w.Show();
        _dbgLog?.Invoke("flip window shown (screen change)");
        _ = Task.Delay(4000).ContinueWith(_ => _app.Dispatcher.Invoke(w.Close));
    }
#endif

    public void Dispose()
    {
        _bridge?.Dispose();
        if (_recording && _recorder is not null)
        {
            // exiting mid-recording: finish the clip instead of leaving raw segments in %TEMP%
            _recording = false; StopEffects(); _bar?.Close(); CloseFocus();
            try { Task.Run(() => _recorder.StopAsync()).Wait(TimeSpan.FromSeconds(30)); } catch (Exception) { }
        }
        _monitor?.Dispose(); _monitor = null;
        StopEffects();
        _hotkeys?.UnregisterAll();
        _hk?.Dispose();
        _tray?.Dispose();
    }
}

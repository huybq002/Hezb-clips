using System;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using HezbClips.Core.Localization;
using HezbClips.Core.Settings;
using HezbClips.Core.Tools;

namespace HezbClips.App;

/// <summary>Update state and steps shared by the main-window banner, the tray and Settings > Nâng cao:
/// check (GitHub releases), download with SHA-256 check, then hand over to the installer after the app exits.
/// Nothing is installed without the user pressing "Cập nhật".</summary>
public sealed class UpdateFlow
{
    /// <summary>Not /VERYSILENT: the user sees the installer's progress. The app is already gone, so the AppMutex does not block it.</summary>
    const string SetupArgs = "/SILENT /NORESTART /CLOSEAPPLICATIONS /SP-";

    readonly AppSettings _s;
    readonly Action _save;
    readonly Func<bool> _recording, _windowShown;
    readonly Action<string, string, Action?> _balloon;
    readonly Action _showBanner, _exit;
    readonly HttpClient _http = NewHttp();
    readonly UpdateChecker _checker;
    CancellationTokenSource? _cts;

    public UpdateFlow(AppSettings s, Action save, Func<bool> recording, Func<bool> windowShown, Action<string, string, Action?> balloon, Action showBanner, Action exit)
    {
        (_s, _save, _recording, _windowShown, _balloon, _showBanner, _exit) = (s, save, recording, windowShown, balloon, showBanner, exit);
        _checker = new UpdateChecker(_http);
    }

    static HttpClient NewHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; // the 15 s limit applies to the check itself (UpdateChecker)
        c.DefaultRequestHeaders.UserAgent.ParseAdd(UpdateChecker.UserAgent);
        return c;
    }

    public static string UpdatesDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HezbClips", "updates");

    public Version Current { get; } = RunningVersion();

    static Version RunningVersion()
    {
        var v = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0);
#if DEBUG
        // test seam (Debug builds only): pretend to be an older version so a released version counts as an update
        if (UpdateChecker.ParseVersion(Environment.GetEnvironmentVariable("HEZB_FAKE_VERSION")) is { } fake) return fake;
#endif
        return v;
    }

    public UpdateInfo? Pending { get; private set; }
    public bool Busy { get; private set; }
    public double Progress { get; private set; }
    public string Status { get; private set; } = "";
    public bool Recording => _recording();
    public event Action? Changed;

    void Raise() => Changed?.Invoke();

    /// <summary>Delete installers an earlier update left behind.</summary>
    public void Cleanup() => UpdateChecker.CleanupDownloads(UpdatesDir);

    /// <summary>Quiet check at start (throttle, recording and skip rules live in UpdateChecker.AutoCheckAsync).</summary>
    public async Task AutoCheckAsync()
    {
        var info = await _checker.AutoCheckAsync(_s, Current, _recording(), DateTime.UtcNow, _save);
        if (info is null) return;
        Pending = info; Status = "";
        Raise();
        if (!_windowShown())
            _balloon(Loc.T("Có bản cập nhật Hezb Clips"), Loc.T("Có bản {0}. Bấm để xem và cập nhật.", info.Version), _showBanner);
    }

    /// <summary>Manual check (Settings): always asks, and throws <see cref="UpdateCheckException"/> with a message for the user.</summary>
    public async Task<UpdateInfo?> CheckAsync(string feedUrl)
    {
        var info = await _checker.CheckAsync(feedUrl, Current);
        _s.LastUpdateCheck = DateTime.UtcNow; try { _save(); } catch (Exception) { }
        Pending = info; Status = "";
        Raise();
        return info;
    }

    public void Skip()
    {
        if (Pending is null) return;
        _s.SkippedVersion = Pending.Version;
        try { _save(); } catch (Exception) { }
        Pending = null; Raise();
    }

    public void Later() { Pending = null; Raise(); }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Download and verify, then start the installer behind a short delay and exit the app so setup can replace the files.</summary>
    public async Task InstallAsync(UpdateInfo info, IProgress<double>? extra = null)
    {
        if (Busy) return;
        if (_recording()) throw new InvalidOperationException(Loc.T("Đang quay, hãy cập nhật sau khi dừng quay."));
        Busy = true; Progress = 0; Status = Loc.T("Đang tải…");
        _cts = new CancellationTokenSource();
        Raise();
        string setup;
        try
        {
            var p = new Progress<double>(v => { Progress = v; extra?.Report(v); Raise(); });
            var ct = _cts.Token;
            setup = await Task.Run(() => _checker.DownloadAsync(info, UpdatesDir, p, ct), ct);
        }
        catch (OperationCanceledException) { Busy = false; Status = Loc.T("Đã hủy tải."); Raise(); return; }
        catch (Exception ex) { Busy = false; Status = Loc.T("Không cập nhật được: ") + ex.Message; Raise(); throw; }
        finally { _cts?.Dispose(); _cts = null; }

        if (_recording()) { Busy = false; Status = Loc.T("Đã tải xong. Đang quay nên chưa cài; bấm Cập nhật lại sau khi dừng quay."); Raise(); return; }
        Status = Loc.T("Đang mở trình cài đặt…"); Raise();
        try { Launch(setup); }
        catch (Exception ex) { Busy = false; Status = Loc.T("Không cập nhật được: ") + ex.Message; Raise(); throw; }
        _exit();
    }

    /// <summary>`cmd` waits about two seconds (ping) while this app exits and drops its single-instance mutex, then runs setup; setup relaunches the app.</summary>
    static void Launch(string setup)
    {
        var args = SetupArgs;
#if DEBUG
        // test seam (Debug builds only): extra installer arguments, e.g. /DIR="C:\temp\x" so a test does not touch the real installation
        if (Environment.GetEnvironmentVariable("HEZB_UPDATE_SETUP_ARGS") is { Length: > 0 } extra) args += " " + extra;
#endif
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & \"{setup}\" {args}")
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
    }
}

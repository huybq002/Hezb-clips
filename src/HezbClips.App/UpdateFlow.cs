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

/// <summary>Update state and steps for Settings > Nâng cao: silent check (GitHub releases), download with SHA-256 check,
/// then hand over to the installer after the app exits. Nothing is installed without the user pressing "Cập nhật ngay".</summary>
public sealed class UpdateFlow
{
    /// <summary>Not /VERYSILENT: the user sees the installer's progress. The app is already gone, so the AppMutex does not block it.</summary>
    const string SetupArgs = "/SILENT /NORESTART /CLOSEAPPLICATIONS /SP-";

    readonly AppSettings _s;
    readonly Action _save;
    readonly Func<bool> _recording;
    readonly Action _exit;
    readonly HttpClient _http = NewHttp();
    readonly UpdateChecker _checker;
    CancellationTokenSource? _cts;
    bool _checking;

    public UpdateFlow(AppSettings s, Action save, Func<bool> recording, Action exit)
    {
        (_s, _save, _recording, _exit) = (s, save, recording, exit);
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

    /// <summary>Silent check: at start (24 h throttle) or when Settings opens (1 h); failures show nothing.</summary>
    public async Task CheckSilentAsync(TimeSpan? minAge = null)
    {
        if (Busy || Pending is not null || _checking) return;
        _checking = true;
        UpdateInfo? info;
        try { info = await _checker.AutoCheckAsync(_s, Current, _recording(), DateTime.UtcNow, _save, minAge); }
        finally { _checking = false; }
        if (info is null) return;
        Pending = info; Raise();
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Download and verify, then start the installer behind a short delay and exit the app so setup can replace the files.</summary>
    public async Task InstallAsync(UpdateInfo info)
    {
        if (Busy) return;
        if (_recording()) { Status = Loc.T("Đang quay, hãy cập nhật sau khi dừng quay."); Raise(); return; }
        Busy = true; Progress = 0; Status = Loc.T("Đang tải…");
        _cts = new CancellationTokenSource();
        Raise();
        string setup;
        try
        {
            var p = new Progress<double>(v => { Progress = v; Raise(); });
            var ct = _cts.Token;
            setup = await Task.Run(() => _checker.DownloadAsync(info, UpdatesDir, p, ct), ct);
        }
        catch (OperationCanceledException) { Busy = false; Status = Loc.T("Đã hủy tải."); Raise(); return; }
        catch (Exception ex) { Busy = false; Status = Loc.T("Không cập nhật được: ") + ex.Message; Raise(); return; }
        finally { _cts?.Dispose(); _cts = null; }

        if (_recording()) { Busy = false; Status = Loc.T("Đã tải xong. Đang quay nên chưa cài; bấm Cập nhật lại sau khi dừng quay."); Raise(); return; }
        Status = Loc.T("Đang mở trình cài đặt…"); Raise();
        try { Launch(setup); }
        catch (Exception ex) { Busy = false; Status = Loc.T("Không cập nhật được: ") + ex.Message; Raise(); return; }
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

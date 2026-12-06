using System.Diagnostics;
using System.Runtime.InteropServices;
using Rectangle = System.Drawing.Rectangle;
using HezbClips.Core.Capture;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace HezbClips.Capture;

/// <summary>Emits BGRA frames of one WINDOW (Windows Graphics Capture of the HWND) at a fixed fps. The picture is the window's own
/// content: it follows the window when it is moved and is not hidden by windows in front of it. The output size is fixed at Start
/// (the width and height of the Rectangle passed in; its position is ignored): a frame of a resized window is scaled to fit and
/// padded with black. A window that stops updating (or is minimised, when WGC delivers nothing) keeps producing the last frame.
/// The buffer passed to the callback is reused: the consumer must copy or write it synchronously.
/// Cost: the GPU->CPU copy of every arriving frame (like the region source) plus, only while the window size differs from the
/// output size, one nearest-neighbour pass per output frame (see FrameFit.Blit: a few ms at 1080p).</summary>
public sealed class WgcWindowFrameSource(IntPtr hwnd, bool showCursor = true) : IVideoFrameSource
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    bool _fineTimer;

    [ComImport, Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureSession3
    {
        void GetIids(out int count, out IntPtr iids);
        void GetRuntimeClassName(out IntPtr name);
        void GetTrustLevel(out int level);
        [return: MarshalAs(UnmanagedType.U1)] bool get_IsBorderRequired();
        void put_IsBorderRequired([MarshalAs(UnmanagedType.U1)] bool value);
    }

    /// <summary>The output size a recording of this window would get now: its capture size rounded down to even numbers, within 4K.</summary>
    public static (int W, int H) QuerySize(IntPtr hwnd)
    {
        var s = WgcInterop.ItemForWindow(hwnd).Size;
        return FrameFit.InitialSize(s.Width, s.Height);
    }

    /// <summary>The window was destroyed (raised on a Windows thread).</summary>
    public event Action? Closed;
    /// <summary>The window's content size changed: new width and height (raised on a Windows thread).</summary>
    public event Action<int, int>? ContentResized;
    /// <summary>Whether the yellow capture border could be switched off (Windows 11 22H2+); set after Start.</summary>
    public bool? BorderHidden { get; private set; }
    public Action<string>? Log { get; set; }

    readonly object _lock = new();
    GraphicsCaptureItem? _item;
    Direct3D11CaptureFramePool? _pool;
    GraphicsCaptureSession? _session;
    FrameReader? _reader;
    Vortice.Direct3D11.ID3D11Device? _dev;
    Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice? _winDev;
    byte[] _raw = Array.Empty<byte>(); int _rawW, _rawH;
    byte[]? _out; int _outW, _outH;
    bool _hasFrame, _dirty, _stopped;
    int _poolW, _poolH;
    CancellationTokenSource? _cts;
    Task? _pump;
    Windows.Foundation.TypedEventHandler<GraphicsCaptureItem, object>? _closedHandler;
    Windows.Foundation.TypedEventHandler<Direct3D11CaptureFramePool, object>? _arrivedHandler;

    public void Start(Rectangle region, int fps, Action<ReadOnlyMemory<byte>> onFrame)
    {
        _outW = region.Width & ~1; _outH = region.Height & ~1;
        if (_outW < 2 || _outH < 2) throw new ArgumentException("window size too small", nameof(region));
        _stopped = false; _hasFrame = false; _dirty = false;
        _out = new byte[_outW * _outH * 4];
        for (int i = 3; i < _out.Length; i += 4) _out[i] = 255;

        var item = _item = WgcInterop.ItemForWindow(hwnd);
        _closedHandler = (_, _) => { Log?.Invoke("source: window closed"); Closed?.Invoke(); };
        item.Closed += _closedHandler;
        _dev = WgcInterop.CreateDevice();
        _winDev = WgcInterop.ToWinRt(_dev);
        _reader = new FrameReader(_dev);
        var size = item.Size;
        _poolW = size.Width > 0 ? size.Width : _outW; _poolH = size.Height > 0 ? size.Height : _outH;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winDev, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, new SizeInt32 { Width = _poolW, Height = _poolH });
        _arrivedHandler = (s, _) => OnArrived(s);
        _pool.FrameArrived += _arrivedHandler;
        _session = _pool.CreateCaptureSession(item);
        try { _session.IsCursorCaptureEnabled = showCursor; } catch (Exception) { /* older Windows: cursor stays */ }
        BorderHidden = TryHideBorder(_session);
        Log?.Invoke($"source: item {size.Width}x{size.Height} -> output {_outW}x{_outH}, cursor={showCursor}, borderHidden={BorderHidden}");
        _session.StartCapture();

        timeBeginPeriod(1); _fineTimer = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _pump = Task.Run(() =>
        {
            var interval = TimeSpan.FromSeconds(1.0 / fps);
            var sw = Stopwatch.StartNew(); long n = 0;
            while (!ct.IsCancellationRequested)
            {
                var due = interval * (++n) - sw.Elapsed;
                if (due > TimeSpan.Zero) Thread.Sleep(due);
                lock (_lock)
                {
                    if (!_hasFrame || _stopped) continue;
                    if (_dirty) { FrameFit.Blit(_raw, _rawW, _rawH, _out!, _outW, _outH); _dirty = false; }
                    onFrame(_out!);
                }
            }
        });
    }

    void OnArrived(Direct3D11CaptureFramePool s)
    {
        using var f = s.TryGetNextFrame();
        if (f is null || _stopped) return;
        int cw = f.ContentSize.Width, ch = f.ContentSize.Height;
        if (cw <= 0 || ch <= 0) return;
        // a minimised window has no real content: keep the last good frame
        if (IsIconic(hwnd)) return;
        int rw = Math.Min(cw, _poolW), rh = Math.Min(ch, _poolH);
        lock (_lock)
        {
            if (_stopped || _reader is null) return;
            if (_raw.Length < rw * rh * 4) _raw = new byte[rw * rh * 4];
            _reader.Read(f, new Rectangle(0, 0, rw, rh), _raw);
            if (rw != _rawW || rh != _rawH) Log?.Invoke($"source: frame {rw}x{rh} (output {_outW}x{_outH})");
            _rawW = rw; _rawH = rh; _hasFrame = true; _dirty = true;
        }
        if (cw != _poolW || ch != _poolH)
        {
            _poolW = cw; _poolH = ch;
            try { s.Recreate(_winDev!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, new SizeInt32 { Width = cw, Height = ch }); }
            catch (Exception ex) { Log?.Invoke("source: Recreate failed: " + ex.Message); }
            ContentResized?.Invoke(cw, ch);
        }
    }

    // IsBorderRequired = false needs Windows 11 22H2+ (build 22621); the 19041 projection does not have it, so go through the ABI interface
    static bool TryHideBorder(GraphicsCaptureSession session)
    {
        try
        {
            if (!Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired")) return false;
            var s3 = WinRT.CastExtensions.As<IGraphicsCaptureSession3>(session);
            s3.put_IsBorderRequired(false);
            return !s3.get_IsBorderRequired();
        }
        catch (Exception) { return false; }
    }

    public void Stop()
    {
        lock (_lock) { _stopped = true; }
        _cts?.Cancel();
        try { _pump?.Wait(2000); } catch (AggregateException) { }
        if (_fineTimer) { timeEndPeriod(1); _fineTimer = false; }
        if (_pool is not null && _arrivedHandler is not null) _pool.FrameArrived -= _arrivedHandler;
        if (_item is not null && _closedHandler is not null) _item.Closed -= _closedHandler;
        _session?.Dispose(); _pool?.Dispose();
        lock (_lock) { _reader?.Dispose(); }
        _dev?.Dispose();
        _session = null; _pool = null; _reader = null; _dev = null; _winDev = null; _item = null; _pump = null; _arrivedHandler = null; _closedHandler = null;
    }
}

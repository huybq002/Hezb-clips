using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HezbClips.Core.Video;

namespace HezbClips.App.Windows;

/// <summary>The edit list's history (undo / redo), the crop frame, the summary line and the export.</summary>
public sealed partial class VideoEditorWindow
{
    // ---------- history ----------

    sealed record HistoryStep(string Name, EditState Before, EditState After);

    readonly Stack<HistoryStep> _undo = new();
    readonly Stack<HistoryStep> _redo = new();
    HistoryStep? _exportedTop;   // the step on top when the file was last exported: dirty = top differs

    bool Dirty => !ReferenceEquals(_undo.Count > 0 ? _undo.Peek() : null, _exportedTop);

    /// <summary>Apply a change: it can be undone, and anything that was undone before is forgotten.</summary>
    void Commit(string name, EditState next)
    {
        _undo.Push(new HistoryStep(name, _cur, next)); _redo.Clear();
        _cur = next;
        Refresh();
    }

    void Undo()
    {
        if (_exporting) return;
        if (_overlay.Editing) CancelCrop(false);
        if (_undo.Count == 0) { Hud("", "Không còn gì để hoàn tác", ok: false); return; }
        var st = _undo.Pop(); _redo.Push(st); _cur = st.Before;
        Refresh();
        Hud("", "Đã hoàn tác: " + st.Name);
    }

    void Redo()
    {
        if (_exporting) return;
        if (_overlay.Editing) CancelCrop(false);
        if (_redo.Count == 0) { Hud("", "Không còn gì để làm lại", ok: false); return; }
        var st = _redo.Pop(); _undo.Push(st); _cur = st.After;
        Refresh();
        Hud("", "Đã làm lại: " + st.Name);
    }

    /// <summary>Redraw everything that shows the edit list: timeline blocks, chips, controls, summary, preview settings.</summary>
    void Refresh()
    {
        _syncing = true;
        try
        {
            _speed.SelectedIndex = Array.IndexOf(VideoEditPlan.SpeedSteps, _cur.Speed);
            _mute.IsChecked = _cur.Mute;
        }
        finally { _syncing = false; }
        _media.SpeedRatio = _cur.Speed; _media.IsMuted = _cur.Mute;
        _timeline.Cuts = _cur.Cuts;
        if (!_overlay.Editing) _overlay.Crop = CropAsRect(_cur.Crop);
        BuildChips();
        UpdateMarks(); UpdatePlayhead();
        RefreshButtons();

        var plan = Plan(_cur);
        if (_info is { } i)
        {
            var parts = new List<string>();
            if (_cur.Cuts.Count > 0) parts.Add($"cắt bỏ {_cur.Cuts.Count} đoạn ({FormatTime(i.Duration - plan.KeptDuration(i.Duration), false)})");
            if (_cur.Speed != 1) parts.Add("tốc độ " + SpeedText(_cur.Speed));
            if (plan.EffectiveCrop(i.Width, i.Height) is { } c) parts.Add($"khung {c.Width} × {c.Height}");
            if (_cur.Mute && i.HasAudio) parts.Add("không tiếng");
            _summary.Text = $"Độ dài mới: {FormatTime(plan.OutputDuration(i.Duration), false)} (từ {FormatTime(i.Duration, false)})";
            _detail.Text = parts.Count > 0 ? "Gồm: " + string.Join(" · ", parts) : "Chưa có chỉnh sửa nào. Kết quả sẽ lưu thành file mới, video gốc giữ nguyên.";
        }
        else { _summary.Text = "Đang đọc video…"; _detail.Text = ""; }
        Title = "Hezb Clips — Sửa video · " + Path.GetFileName(_path) + (Dirty ? "  ●" : "");
    }

    void RefreshButtons()
    {
        if (_exporting) return;
        _actions["undo"].IsEnabled = _undo.Count > 0;
        _actions["redo"].IsEnabled = _redo.Count > 0;
        _actions["resetCrop"].IsEnabled = _cur.Crop is not null || _overlay.Editing;
    }

    void BuildChips()
    {
        _chips.Children.Clear();
        if (_cur.Cuts.Count == 0)
        {
            _chips.Children.Add(new TextBlock { Text = "Chưa cắt đoạn nào. Đặt điểm đầu (I), điểm cuối (O) rồi nhấn Enter. Có thể cắt nhiều đoạn ở bất kỳ đâu.", Foreground = Ui.Brush("TextDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            return;
        }
        var red = Color.FromRgb(229, 72, 77);
        for (int i = 0; i < _cur.Cuts.Count; i++)
        {
            var idx = i; var (s, e) = _cur.Cuts[i];
            var label = new TextBlock
            {
                Text = $"{i + 1}.  {FormatTime(s, true)} – {FormatTime(e, true)}  ({(e - s).TotalSeconds:0.#} s)", Foreground = Ui.Brush("Text"), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Nhấp để nhảy tới đoạn này",
            };
            label.MouseLeftButtonUp += (_, _) => { Pause(); Seek(s); };
            var remove = new Button { Content = Ui.Glyph("", 11), Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Bỏ đoạn cắt này (giữ lại đoạn video)", Style = Ui.Style("IconButton") };
            System.Windows.Automation.AutomationProperties.SetAutomationId(remove, "chipRemove" + i);
            remove.Click += (_, _) => RemoveCut(idx);
            _chips.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(45, red.R, red.G, red.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(170, red.R, red.G, red.B)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 3, 4, 3), Margin = new Thickness(0, 0, 8, 6),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, remove } },
            });
        }
    }

    // ---------- crop ----------

    Rect? _draft;

    static Rect? CropAsRect(CropRect? c) => c is null ? null : new Rect(c.X, c.Y, c.Width, c.Height);

    void SetCropToggle(bool on) { _syncing = true; try { _cropToggle.IsChecked = on; } finally { _syncing = false; } }

    void StartCrop()
    {
        if (_info is null || _overlay.Editing) return;
        Pause();
        SetCropToggle(true);
        _draft = CropAsRect(_cur.Crop);
        _overlay.Crop = _draft; _overlay.Editing = true;
        UpdateCropBar(); RefreshButtons();
        Hud("", "Kéo trên video để chọn khung cần giữ · kéo tay nắm để chỉnh · Enter để áp dụng · Esc để hủy");
    }

    void UpdateCropBar()
    {
        _cropBar.Visibility = _overlay.Editing && _draft is { Width: >= 16, Height: >= 16 } ? Visibility.Visible : Visibility.Collapsed;
        if (_draft is { } d && _info is { } i)
        {
            var n = new CropRect((int)d.X, (int)d.Y, (int)Math.Round(d.Width), (int)Math.Round(d.Height)).Normalized(i.Width, i.Height);
            _cropSize.Text = $"{n.Width} × {n.Height} px";
        }
    }

    void EndCropEditing()
    {
        _overlay.Editing = false; SetCropToggle(false); _draft = null;
        _cropBar.Visibility = Visibility.Collapsed;
        _overlay.Crop = CropAsRect(_cur.Crop);
        RefreshButtons();
    }

    void CancelCrop(bool announce)
    {
        if (!_overlay.Editing) { SetCropToggle(false); return; }
        EndCropEditing();
        if (announce) Hud("", "Đã hủy khung cắt", ok: false);
    }

    void ApplyCrop()
    {
        if (_info is not { } i || !_overlay.Editing) return;
        if (_draft is not { Width: >= 16, Height: >= 16 } d) { Hud("", "Hãy kéo một khung trên video trước", ok: false); return; }
        var n = new CropRect((int)d.X, (int)d.Y, (int)Math.Round(d.Width), (int)Math.Round(d.Height)).Normalized(i.Width, i.Height);
        var full = n.X == 0 && n.Y == 0 && n.Width == i.Width && n.Height == i.Height;
        EndCropEditing();
        if (full) { Hud("", "Khung cắt phủ toàn bộ hình, không cần cắt", ok: false); return; }
        if (n == _cur.Crop) return;
        Commit("khung cắt", _cur with { Crop = n });
        Hud("", $"Đã đặt khung cắt {n.Width} × {n.Height} px (Ctrl+Z để hoàn tác)");
    }

    void ResetCrop()
    {
        if (_overlay.Editing) { _draft = null; _overlay.Crop = null; UpdateCropBar(); Hud("", "Đã xóa khung đang vẽ"); RefreshButtons(); return; }
        if (_cur.Crop is null) { Hud("", "Chưa có khung cắt nào", ok: false); return; }
        Commit("bỏ khung cắt", _cur with { Crop = null });
        Done(_actions["resetCrop"], "Đã đặt lại", "Đã bỏ khung cắt, giữ toàn bộ khung hình (Ctrl+Z để lấy lại)");
    }

    // ---------- export ----------

    CancellationTokenSource? _cts;
    string? _lastOutput;

    async Task ExportAsync()
    {
        if (_info is not { } info || _exporting) return;
        if (_overlay.Editing) ApplyCrop();
        var plan = Plan(_cur);
        if (plan.KeptSegments(info.Duration).Count == 0) { Hud("", "Đã cắt bỏ toàn bộ video, không còn gì để xuất", ok: false); return; }
        if (plan.IsNoOp(info.Duration, info.Width, info.Height, info.HasAudio)) { Hud("", "Chưa có chỉnh sửa nào để xuất", ok: false); return; }

        Pause();
        _exporting = true; _cts = new CancellationTokenSource();
        var token = _cts.Token;
        SetBusy(true);
        try
        {
            var progress = new Progress<double>(p => { _bar.Value = p; _percent.Text = $"{(int)(p * 100)}%"; });
            var output = await _svc.RunAsync(_path, plan, info, progress, token);
            _lastOutput = output; _exportedTop = _undo.Count > 0 ? _undo.Peek() : null;
            SetBusy(false);
            _openFolder.Visibility = Visibility.Visible;
            Done(_export, "Đã xuất", $"Đã lưu {Path.GetFileName(output)} ({FormatTime(plan.OutputDuration(info.Duration), false)}). Video gốc giữ nguyên.");
            _onExported?.Invoke(output);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false);
            Hud("", "Đã hủy xuất video. Không có file nào được tạo.", ok: false);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            Hud("", "Xuất video lỗi: " + ex.Message, ok: false);
        }
        finally { _exporting = false; _cts?.Dispose(); _cts = null; Refresh(); }
    }

    /// <summary>While ffmpeg works the edit controls are locked and a progress bar with a Cancel button shows instead.</summary>
    void SetBusy(bool busy)
    {
        _bar.Value = 0; _percent.Text = "0%";
        _bar.Visibility = _percent.Visibility = _cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) _openFolder.Visibility = Visibility.Collapsed;
        _export.IsEnabled = !busy;
        foreach (var b in _actions.Values) b.IsEnabled = !busy;
        _play.IsEnabled = _speed.IsEnabled = _cropToggle.IsEnabled = _timeline.IsEnabled = !busy;
        _mute.IsEnabled = !busy && (_info?.HasAudio ?? false);
        if (!busy) { _exporting = false; RefreshButtons(); }
    }

    // ---------- closing ----------

    void OnClosing(object? s, System.ComponentModel.CancelEventArgs e)
    {
        if (_exporting)
        {
            if (MessageBox.Show(this, "Đang xuất video. Hủy xuất và đóng?", "Hezb Clips", MessageBoxButton.YesNo) != MessageBoxResult.Yes) { e.Cancel = true; return; }
            _cts?.Cancel(); // kills ffmpeg right away
            return;
        }
        if (Dirty && MessageBox.Show(this, "Các chỉnh sửa chưa được xuất thành video. Đóng và bỏ chúng?", "Hezb Clips", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            e.Cancel = true;
    }

    /// <summary>Stop everything that could keep running: ffmpeg, the preview clock, and the file lock held by the preview.</summary>
    void Shutdown()
    {
        _cts?.Cancel();
        _tick.Stop();
        try { _media.Stop(); _media.Close(); } catch (Exception) { /* nothing to release */ }
        _media.Source = null;
    }
}

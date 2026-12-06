using HezbClips.Core.Localization;

namespace HezbClips.Core.Translation;

/// <summary>Why a translation failed; the UI shows <see cref="TranslateException.Message"/> (already localised, never contains the text).</summary>
public enum TranslateError { Config, BadKey, RateLimited, QuotaExceeded, BadRequest, Server, Network, Timeout, InvalidResponse }

public sealed class TranslateException(TranslateError kind, int status, string message) : Exception(message)
{
    public TranslateError Kind { get; } = kind;
    /// <summary>HTTP status, or 0 when there was none.</summary>
    public int Status { get; } = status;

    /// <summary>Map an HTTP status to an error. <paramref name="detail"/> is the server's own error text (never the user's text).</summary>
    public static TranslateException FromStatus(int status, string? detail = null) => status switch
    {
        401 or 403 => new(TranslateError.BadKey, status, Loc.T("Khóa API không đúng hoặc không có quyền (lỗi {0}). Kiểm tra lại khóa trong Cài đặt > Ảnh > Dịch.", status)),
        429 => new(TranslateError.RateLimited, status, Loc.T("Dịch quá nhiều lần liên tiếp hoặc hết hạn mức tạm thời (lỗi 429). Thử lại sau ít phút.")),
        456 => new(TranslateError.QuotaExceeded, status, Loc.T("Đã hết hạn mức ký tự của DeepL (lỗi 456). Chờ sang kỳ mới hoặc nâng gói.")),
        400 or 413 or 422 => new(TranslateError.BadRequest, status, Loc.T("Dịch vụ từ chối yêu cầu (lỗi {0}).", status) + Detail(detail)),
        404 => new(TranslateError.BadRequest, status, Loc.T("Không tìm thấy dịch vụ ở địa chỉ này (lỗi 404). Kiểm tra địa chỉ máy chủ.")),
        _ => new(TranslateError.Server, status, Loc.T("Dịch vụ dịch báo lỗi {0}.", status) + Detail(detail)),
    };

    static string Detail(string? d) => string.IsNullOrWhiteSpace(d) ? "" : " " + (d.Length > 160 ? d[..160] : d);

    public static TranslateException Network() => new(TranslateError.Network, 0, Loc.T("Không kết nối được tới dịch vụ dịch. Kiểm tra mạng hoặc địa chỉ máy chủ."));
    public static TranslateException Timeout() => new(TranslateError.Timeout, 0, Loc.T("Dịch vụ không trả lời trong 15 giây."));
    public static TranslateException Invalid() => new(TranslateError.InvalidResponse, 0, Loc.T("Dịch vụ trả về dữ liệu không đọc được."));
}

/// <summary>Online translation behind a small seam; implementations take an injected <see cref="HttpClient"/> so tests use a fake handler.</summary>
public interface ITranslator
{
    /// <summary>Name for messages ("DeepL", the server host).</summary>
    string ServiceName { get; }

    /// <summary>Translate <paramref name="text"/> into <paramref name="targetLanguage"/> (two-letter code from <see cref="TranslateLanguages"/>).
    /// Throws <see cref="TranslateException"/>; caller cancellation throws <see cref="OperationCanceledException"/>.</summary>
    Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken ct = default);
}

/// <summary>Target languages offered in the UI.</summary>
public static class TranslateLanguages
{
    public static readonly IReadOnlyList<(string Code, string Native)> All = new[]
    {
        ("vi", "Tiếng Việt"), ("en", "English"), ("zh", "中文"), ("ja", "日本語"), ("ko", "한국어"),
        ("fr", "Français"), ("de", "Deutsch"), ("es", "Español"), ("ru", "Русский"), ("th", "ไทย"),
    };

    public static string Normalize(string? code) =>
        All.Any(l => l.Code == code) ? code! : "vi";
}

/// <summary>Cuts long text into pieces that fit one request: whole lines first, a single over-long line at a safe character boundary.</summary>
public static class TextSplitter
{
    /// <summary>Pieces joined with "\n" give the original text (lines are only grouped, never altered). <paramref name="size"/> measures a piece.</summary>
    public static IReadOnlyList<string> Split(string text, int max, Func<string, int>? size = null)
    {
        size ??= s => s.Length;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var pieces = new List<string>(); var cur = new System.Text.StringBuilder();
        void Flush() { if (cur.Length > 0 || pieces.Count == 0) pieces.Add(cur.ToString()); cur.Clear(); }
        foreach (var line in lines)
        {
            if (size(line) > max)
            {
                if (cur.Length > 0) Flush();
                foreach (var part in Hard(line, max, size)) pieces.Add(part);
                continue;
            }
            if (cur.Length > 0 && size(cur + "\n" + line) > max) Flush();
            if (cur.Length > 0) cur.Append('\n');
            cur.Append(line);
        }
        if (cur.Length > 0 || pieces.Count == 0) pieces.Add(cur.ToString());
        return pieces;
    }

    static IEnumerable<string> Hard(string line, int max, Func<string, int> size)
    {
        int i = 0;
        while (i < line.Length)
        {
            int n = 1;
            while (i + n < line.Length && size(line.Substring(i, n + 1)) <= max) n++;
            if (n > 1 && char.IsHighSurrogate(line[i + n - 1])) n--; // never split a surrogate pair
            yield return line.Substring(i, n);
            i += n;
        }
    }
}

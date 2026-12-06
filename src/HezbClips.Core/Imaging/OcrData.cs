using System.Security.Cryptography;
using HezbClips.Core.Tools;
using HezbClips.Core.Localization;

namespace HezbClips.Core.Imaging;

/// <summary>Tesseract language data (Vietnamese, English, Chinese, Japanese, Korean; "tessdata_fast" release 4.1.0): where to find it, and how to fetch and verify it.</summary>
public static class OcrData
{
    /// <summary>Default Tesseract language string: Vietnamese first, English for mixed text.</summary>
    public const string DefaultLanguages = "vie+eng";
    /// <summary>Kept for existing callers: same as <see cref="DefaultLanguages"/>.</summary>
    public const string Languages = DefaultLanguages;

    public sealed record DataFile(string Name, string Url, string Sha256, long Size);

    /// <summary>One recognisable language: Tesseract code, file, and the pinned size / SHA-256 of that file (tessdata_fast 4.1.0).</summary>
    public sealed record OcrLanguage(string Code, string Native, string File, long Size, string Sha256)
    {
        /// <summary>Name for the UI: Vietnamese / English through <see cref="Loc"/>; CJK languages in their own script.</summary>
        public string DisplayName => Code switch { "vie" => Loc.T("Tiếng Việt"), "eng" => Loc.T("English"), _ => Native };
        public DataFile ToDataFile() => new(File, Base + File, Sha256, Size);
    }

    const string Base = "https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/4.1.0/";

    /// <summary>The single source of truth for OCR data. The installer (.iss) mirrors vie and eng only; the rest download on first use.</summary>
    public static readonly IReadOnlyList<OcrLanguage> All = new[]
    {
        new OcrLanguage("vie", "Tiếng Việt", "vie.traineddata", 531275, "79df64caf7bcfb2a27df5042ecb6121e196eada34da774956995747636d5bfa1"),
        new OcrLanguage("eng", "English", "eng.traineddata", 4113088, "7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2"),
        new OcrLanguage("chi_sim", "简体中文", "chi_sim.traineddata", 2469156, "a5fcb6f0db1e1d6d8522f39db4e848f05984669172e584e8d76b6b3141e1f730"),
        new OcrLanguage("chi_tra", "繁體中文", "chi_tra.traineddata", 2366642, "529c5b5797d64b126065cd55f2bb4c7fd7b15790798091b1ff259941a829330b"),
        new OcrLanguage("jpn", "日本語", "jpn.traineddata", 2471260, "1f5de9236d2e85f5fdf4b3c500f2d4926f8d9449f28f5394472d9e8d83b91b4d"),
        new OcrLanguage("kor", "한국어", "kor.traineddata", 1677415, "6b85e11d9bbf07863b97b3523b1b112844c43e713df8b66418a081fd1060b3b2"),
    };

    /// <summary>Data files of the default combination (vie + eng), as before.</summary>
    public static readonly IReadOnlyList<DataFile> Files = FilesFor(DefaultLanguages);

    /// <summary>Known languages of a "vie+eng+jpn" string, in manifest order, no duplicates; unknown codes are ignored; empty falls back to the default.</summary>
    public static IReadOnlyList<OcrLanguage> Parse(string? spec)
    {
        var codes = (spec ?? "").Split(new[] { '+', ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var picked = All.Where(l => codes.Contains(l.Code, StringComparer.OrdinalIgnoreCase)).ToList();
        return picked.Count > 0 ? picked : All.Where(l => DefaultLanguages.Split('+').Contains(l.Code)).ToList();
    }

    /// <summary>The "+"-joined code string for <paramref name="spec"/> after <see cref="Parse"/> (what Tesseract is given).</summary>
    public static string Normalize(string? spec) => string.Join('+', Parse(spec).Select(l => l.Code));

    /// <summary>Same as <see cref="Normalize"/> for a list of codes.</summary>
    public static string Join(IEnumerable<string> codes) => Normalize(string.Join('+', codes));

    public static IReadOnlyList<DataFile> FilesFor(string? spec) => Parse(spec).Select(l => l.ToDataFile()).ToList();

    /// <summary>Folder that already holds <paramref name="file"/> (checked in candidate order), or null.</summary>
    public static string? FindFile(IEnumerable<string> candidates, string file) => candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, file)));

    /// <summary>"Tiếng Việt + English" for the UI.</summary>
    public static string DisplayNames(string? spec) => string.Join(" + ", Parse(spec).Select(l => l.DisplayName));

    /// <summary>When the language data are split over several folders (app folder has vie+eng, user folder the rest), Tesseract needs
    /// one folder: copy what is missing in <paramref name="dir"/> from the others when it matches the pinned hash, so only the truly
    /// missing files have to be downloaded.</summary>
    public static void SeedFrom(string dir, IEnumerable<string> others, IReadOnlyList<DataFile> files)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in files)
        {
            var dst = Path.Combine(dir, f.Name);
            if (File.Exists(dst)) continue;
            foreach (var o in others)
            {
                var src = Path.Combine(o, f.Name);
                if (string.Equals(Path.GetFullPath(o), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(src) || new FileInfo(src).Length != f.Size || !VerifySha256(src, f.Sha256)) continue;
                var tmp = dst + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.Copy(src, tmp); File.Move(tmp, dst, overwrite: true); }
                catch (IOException) { try { File.Delete(tmp); } catch (IOException) { } }
                break;
            }
        }
    }

    /// <summary>Folders searched in order: next to the app (installer), then the user's data folder.</summary>
    public static IReadOnlyList<string> Candidates(string appDir, string localAppData) => new[]
    {
        Path.Combine(appDir, "tools", "tessdata"),
        UserDir(localAppData),
    };

    /// <summary>Where the app saves data it downloads itself.</summary>
    public static string UserDir(string localAppData) => Path.Combine(localAppData, "HezbClips", "tessdata");

    /// <summary>First folder that has every language file, or null.</summary>
    public static string? FindDir(IEnumerable<string> candidates, IReadOnlyList<DataFile>? files = null)
    {
        files ??= Files;
        return candidates.FirstOrDefault(d => files.All(f => File.Exists(Path.Combine(d, f.Name))));
    }

    public static bool VerifySha256(string path, string expectedHex)
    {
        using var s = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(s)), expectedHex, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Download whatever is missing into <paramref name="dir"/> (progress 0..1). Each file is checked against its SHA-256
    /// and moved into place only when it matches, so a broken download never leaves a half file behind.</summary>
    public static async Task EnsureAsync(HttpClient http, string dir, IProgress<double>? progress = null, CancellationToken ct = default, IReadOnlyList<DataFile>? files = null)
    {
        files ??= Files;
        Directory.CreateDirectory(dir);
        var todo = files.Where(f => !File.Exists(Path.Combine(dir, f.Name))).ToList();
        double total = todo.Sum(f => (double)f.Size), done = 0;
        var installer = new ToolInstaller(http);
        foreach (var f in todo)
        {
            var tmp = Path.Combine(dir, f.Name + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                var before = done;
                await installer.DownloadAsync(f.Url, tmp, new Progress<double>(p => progress?.Report((before + p * f.Size) / total)), ct);
                if (!VerifySha256(tmp, f.Sha256)) throw new InvalidDataException(Loc.T("Dữ liệu OCR tải về không khớp mã SHA-256: ") + f.Name);
                File.Move(tmp, Path.Combine(dir, f.Name), overwrite: true);
                done += f.Size;
            }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }
        progress?.Report(1);
    }
}

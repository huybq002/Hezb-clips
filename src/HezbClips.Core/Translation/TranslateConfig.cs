using System.Security.Cryptography;
using System.Text;
using HezbClips.Core.Settings;

namespace HezbClips.Core.Translation;

/// <summary>Settings-side logic of the opt-in translation: which service, whether the user already agreed to send text there,
/// and building the translator. The API key is only ever kept encrypted (Windows DPAPI, current user).</summary>
public static class TranslateConfig
{
    public const string DeepL = "deepl", Libre = "libre";

    public static string Provider(AppSettings s) => s.TranslateProvider == Libre ? Libre : DeepL;

    /// <summary>Identity of the service text would go to: "deepl" or "libre:host". Consent is tied to it, so changing the server asks again.</summary>
    public static string ServiceId(AppSettings s)
    {
        if (Provider(s) == DeepL) return DeepL;
        var host = Uri.TryCreate((s.TranslateUrl ?? "").Trim(), UriKind.Absolute, out var u) ? u.Authority.ToLowerInvariant() : "";
        return Libre + ":" + host;
    }

    /// <summary>Name for the confirm dialog ("DeepL" or the server's host).</summary>
    public static string ServiceName(AppSettings s) => Provider(s) == DeepL ? "DeepL" : ServiceId(s)[(Libre.Length + 1)..] is { Length: > 0 } h ? h : "LibreTranslate";

    /// <summary>The "Dịch" button is offered only when translation is on and the service has what it needs (a key, or a usable address).</summary>
    public static bool IsReady(AppSettings s) => s.TranslateEnabled && (Provider(s) == DeepL
        ? !string.IsNullOrWhiteSpace(s.TranslateKeyProtected)
        : LibreTranslateTranslator.EndpointFor(s.TranslateUrl) is not null);

    /// <summary>True until the user has agreed to send text to the current service ("Luôn đồng ý" stores the service id).</summary>
    public static bool NeedsConsent(AppSettings s) => !string.Equals(s.TranslateConsent, ServiceId(s), StringComparison.Ordinal);

    public static void GiveConsent(AppSettings s) => s.TranslateConsent = ServiceId(s);

    /// <summary>Translator for the current settings (the key is decrypted here and kept only inside the translator).</summary>
    public static ITranslator Create(HttpClient http, AppSettings s)
    {
        var key = KeyProtector.Unprotect(s.TranslateKeyProtected) ?? "";
        return Provider(s) == DeepL ? new DeepLTranslator(http, key) : new LibreTranslateTranslator(http, s.TranslateUrl ?? "", key);
    }
}

/// <summary>Windows DPAPI (current user) round trip for the API key, as base64 text for the settings file.</summary>
public static class KeyProtector
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HezbClips.Translate.v1");

    public static bool IsAvailable => OperatingSystem.IsWindows();

    /// <summary>Encrypted base64 of <paramref name="plain"/>; empty input gives "".</summary>
    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));
    }

    /// <summary>The key, or null when empty, damaged, or encrypted for another Windows user.</summary>
    public static string? Unprotect(string? protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), Entropy, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }
}

using HezbClips.Core.Imaging;

namespace HezbClips.Core.Tests;

public class OcrTextCleanerTests
{
    static string[] W(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [Fact] public void Keeps_normal_text() =>
        Assert.Equal("Tổng cộng: 1.250.000 đ", OcrTextCleaner.CleanLine(W("Tổng cộng: 1.250.000 đ")));

    [Fact] public void Drops_border_marks_around_words() =>
        Assert.Equal("Họ và tên", OcrTextCleaner.CleanLine(W("| Họ và tên |")));

    [Fact] public void Drops_symbol_only_lines_and_tokens()
    {
        Assert.Equal("", OcrTextCleaner.CleanLine(W("_ _ — ~ | ] [")));
        Assert.Equal("Mã đơn 12345", OcrTextCleaner.CleanLine(W("~ Mã ■ đơn 12345 ]")));
    }

    [Fact] public void Drops_edge_lookalike_letters_on_longer_lines() =>
        Assert.Equal("Số tài khoản 0123456789", OcrTextCleaner.CleanLine(W("I Số tài khoản 0123456789 l")));

    [Fact] public void Fixes_digit_lookalikes_only_in_numeric_tokens()
    {
        Assert.Equal("Tổng 1.250.000", OcrTextCleaner.CleanLine(W("Tổng 1.250.OOO")));
        Assert.Equal("năm 2024", OcrTextCleaner.CleanLine(W("năm 2O24")));
        Assert.Equal("Hello World A1", OcrTextCleaner.CleanLine(W("Hello World A1"))); // real letters stay
        Assert.Equal("Oil 3", OcrTextCleaner.CleanLine(W("Oil 3")));
    }

    [Fact] public void Keeps_lone_I_on_short_lines() =>
        Assert.Equal("I am", OcrTextCleaner.CleanLine(W("I am")));

    [Fact] public void Drops_mostly_symbol_lines() =>
        Assert.Equal("", OcrTextCleaner.CleanLine(W("a ~~~~ ==== ---- ^^^^ ####")));

    [Fact] public void Drops_single_stray_letter_but_keeps_single_digit()
    {
        Assert.Equal("", OcrTextCleaner.CleanLine(W("x")));
        Assert.Equal("7", OcrTextCleaner.CleanLine(W("7")));
    }

    [Fact] public void Normalises_vietnamese_to_precomposed()
    {
        var decomposed = "Tống"; // ô + combining acute written as separate marks
        var cleaned = OcrTextCleaner.CleanLine(new[] { decomposed });
        Assert.Equal(cleaned.Normalize(System.Text.NormalizationForm.FormC), cleaned);
    }

    [Fact] public void Clean_joins_non_empty_lines()
    {
        var text = OcrTextCleaner.Clean(new[] { W("Dòng một"), W("| _ |"), W("Dòng hai") }, "\n");
        Assert.Equal("Dòng một\nDòng hai", text);
    }

    [Fact] public void Keeps_cjk_punctuation_and_joins_cjk_without_spaces()
    {
        Assert.Equal("你好，世界。截图工具很好用", OcrTextCleaner.CleanLine(W("你好 ， 世界 。 截图 工具 很好用")));
        Assert.Equal("「こんにちは」、世界。", OcrTextCleaner.CleanLine(W("「こんにちは」 、 世界 。")));
        Assert.Equal("（测试）！", OcrTextCleaner.CleanLine(W("（测试） ！")));
        Assert.Equal("你好，世界", OcrTextCleaner.CleanLine(new[] { "你 好，", "世 界" })); // spaces inside a word too
    }

    [Fact] public void Lone_ascii_punctuation_after_cjk_becomes_the_full_width_mark()
    {
        Assert.Equal("你好，世界。", OcrTextCleaner.CleanLine(new[] { "你", "好", ",", "世", "界", "。" }));
        Assert.Equal("你好。", OcrTextCleaner.CleanLine(new[] { "你好", "." }));
        Assert.Equal("Hello world", OcrTextCleaner.CleanLine(new[] { "Hello", ",", "world" }.Where(x => x != ",")));
        Assert.Equal("Hello", OcrTextCleaner.CleanLine(new[] { "Hello", "," })); // after Latin text a lone mark is still noise
    }

    [Fact] public void Mixed_latin_and_cjk_keeps_spaces_around_latin_words()
    {
        Assert.Equal("打开 Hezb Clips 工具", OcrTextCleaner.CleanLine(W("打开 Hezb Clips 工具")));
        Assert.Equal("共 12 个文件", OcrTextCleaner.CleanLine(W("共 12 个 文件")));
    }

    [Fact] public void Korean_words_keep_their_spaces()
    {
        Assert.Equal("안녕하세요, 세계. 화면 캡처 도구가", OcrTextCleaner.CleanLine(W("안녕하세요, 세계. 화면 캡처 도구가")));
    }

    [Fact] public void A_single_han_or_kana_character_is_not_noise()
    {
        Assert.Equal("水", OcrTextCleaner.CleanLine(W("水")));
        Assert.Equal("あ", OcrTextCleaner.CleanLine(W("あ")));
        Assert.Equal("", OcrTextCleaner.CleanLine(W("x")));
    }
}

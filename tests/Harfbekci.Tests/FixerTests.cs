// harfbekci-disable: this file contains mojibake samples on purpose.
using System.Text;

namespace Harfbekci.Tests;

public class FixerTests
{
    [Theory]
    [InlineData("tr_cp1252_mojibake.txt")]
    [InlineData("tr_cp1254_mojibake.txt")]
    [InlineData("tr_iso8859_9_mojibake.txt")]
    [InlineData("tr_double_encoded.txt")]
    [InlineData("tr_oem857_console.txt")]
    [InlineData("tr_nfd.txt")]
    [InlineData("tr_windows1254_saved.txt")]
    public void Repairs_back_to_the_exact_original_bytes(string fixture)
    {
        var result = Fixer.Fix(fixture, Fixtures.Bytes(fixture));
        Assert.True(result.Changed);
        Assert.Empty(result.Remaining);
        Assert.Equal(Fixtures.Bytes("tr_clean.txt"), result.Output);
    }

    [Fact]
    public void Clean_file_is_untouched()
    {
        var bytes = Fixtures.Bytes("tr_clean.txt");
        var result = Fixer.Fix("tr_clean.txt", bytes);
        Assert.False(result.Changed);
        Assert.Same(bytes, result.Output);
    }

    [Fact]
    public void Only_the_broken_literal_changes_in_source_code()
    {
        var result = Fixer.Fix("x.cs", Fixtures.Bytes("tr_partial_mojibake.cs"));
        var text = Encoding.UTF8.GetString(result.Output);
        Assert.Contains("\"Şifre doğrulanamadı, tekrar deneyin.\"", text);
        Assert.Contains("\"Hoş geldiniz, lütfen giriş yapın.\"", text);
        Assert.Equal(Fixtures.Text("tr_partial_mojibake.cs").Length - 3, text.Length);
    }

    [Fact]
    public void Replacement_characters_remain_as_unfixable()
    {
        var result = Fixer.Fix("x.txt", Fixtures.Bytes("tr_replacement_char.txt"));
        Assert.False(result.Changed);
        Assert.NotEmpty(result.Remaining);
        Assert.All(result.Remaining, f => Assert.Equal(FindingKind.ReplacementCharacter, f.Kind));
    }

    [Fact]
    public void Mixed_line_endings_go_to_the_dominant_one_without_a_baseline()
    {
        var result = Fixer.Fix("x.txt", Fixtures.Bytes("tr_mixed_eol.txt"));
        Assert.Equal(LineEnding.Lf, FileSnapshot.FromBytes(result.Output).LineEndings.Kind);
    }

    [Fact]
    public void Line_endings_and_bom_are_restored_from_the_baseline()
    {
        var baseline = Fixtures.Bytes("tr_bom_crlf.txt");
        // The agent rewrote the file: dropped the BOM, converted to LF and broke a letter.
        var edited = Fixtures.Utf8(Fixtures.Text("tr_clean.txt").Replace("yayınladı", "yayÄ±nladÄ±"));
        var result = Fixer.Fix("x.txt", edited, baseline);
        Assert.Equal(baseline, result.Output);
        Assert.Contains(result.Actions, a => a.Contains("BOM"));
    }

    [Fact]
    public void Editorconfig_wins_over_the_baseline()
    {
        var baseline = Fixtures.Bytes("tr_bom_crlf.txt");
        var edited = Fixtures.Bytes("tr_clean.txt");
        var result = Fixer.Fix("x.txt", edited, baseline, new EditorConfigSettings("utf-8", "lf"));
        Assert.False(result.Changed);
    }

    [Fact]
    public void Editorconfig_utf8_bom_adds_a_bom()
    {
        var result = Fixer.Fix("x.txt", Fixtures.Bytes("tr_clean.txt"), settings: new EditorConfigSettings("utf-8-bom", null));
        Assert.True(FileSnapshot.FromBytes(result.Output).HasUtf8Bom);
    }

    [Fact]
    public void Lines_that_existed_in_the_baseline_are_not_rewritten()
    {
        // Somebody committed a mojibake example on purpose; the agent only added a new line.
        var baseline = Fixtures.Utf8("Örnek: Ã¼ yerine ü\n");
        var edited = Fixtures.Utf8("Örnek: Ã¼ yerine ü\nYeni satÄ±r\n");
        var result = Fixer.Fix("x.md", edited, baseline);
        Assert.Equal("Örnek: Ã¼ yerine ü\nYeni satır\n", Encoding.UTF8.GetString(result.Output));
    }

    [Fact]
    public void Low_confidence_matches_are_not_repaired()
    {
        var bytes = Fixtures.Bytes("pt_legit.txt");
        Assert.False(Fixer.Fix("pt.txt", bytes).Changed);
    }

    [Fact]
    public void Repair_reports_the_number_of_layers()
    {
        var (text, count, passes) = MojibakeScanner.Repair("ÃƒÂ§ay");
        Assert.Equal("çay", text);
        Assert.Equal(2, passes);
        Assert.Equal(3, count);
    }

    [Fact]
    public void Undecodable_non_utf8_file_is_not_touched()
    {
        // 0x81 is undefined in Windows-1254, so we cannot safely convert.
        var bytes = new byte[] { 0x61, 0x81, 0xFE, 0x0A };
        var result = Fixer.Fix("x.txt", bytes);
        Assert.False(result.Changed);
        Assert.Contains(result.Remaining, f => f.Kind == FindingKind.InvalidUtf8 && !f.Fixable);
    }
}

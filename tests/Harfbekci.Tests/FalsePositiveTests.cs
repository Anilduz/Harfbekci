// harfbekci-disable: this file contains mojibake samples on purpose.
namespace Harfbekci.Tests;

public class FalsePositiveTests
{
    [Theory]
    [InlineData("pt_legit.txt")]
    [InlineData("fr_legit.txt")]
    [InlineData("de_legit.txt")]
    [InlineData("nordic_legit.txt")]
    [InlineData("es_legit.txt")]
    [InlineData("tr_clean.txt")]
    public void Legitimate_text_is_not_flagged(string fixture)
    {
        Assert.Empty(Fixtures.Analyze(fixture));
    }

    [Theory]
    [InlineData("NÃO")]
    [InlineData("IRMÃ\u201D")]
    [InlineData("MAMÃ\u2026")]
    [InlineData("ÃRVORE")]
    [InlineData("Ålborg")]
    [InlineData("ÄRGER")]
    [InlineData("CÂBLE")]
    public void Real_capital_letters_with_tilde_ring_or_umlaut_are_not_mojibake(string word)
    {
        Assert.Empty(Analyzer.Analyze("x.txt", Fixtures.Utf8(word + " kelimesi\n")));
    }

    [Fact]
    public void Binary_content_is_skipped()
    {
        Assert.Empty(Fixtures.Analyze("sample.dat"));
        Assert.True(FileSnapshot.FromBytes(Fixtures.Bytes("sample.dat")).IsBinary);
    }

    [Fact]
    public void Binary_extensions_are_skipped_by_name()
    {
        Assert.True(FileSnapshot.LooksBinaryByName("logo.PNG"));
        Assert.False(FileSnapshot.LooksBinaryByName("Program.cs"));
    }

    [Fact]
    public void Utf16_files_are_left_alone()
    {
        var bytes = new byte[] { 0xFF, 0xFE }.Concat(System.Text.Encoding.Unicode.GetBytes("Ã¼ test")).ToArray();
        Assert.Empty(Analyzer.Analyze("x.txt", bytes));
    }

    [Fact]
    public void Files_with_a_non_utf8_editorconfig_charset_are_skipped()
    {
        Assert.Empty(Analyzer.Analyze("x.txt", Fixtures.Bytes("tr_windows1254_saved.txt"), settings: new EditorConfigSettings("latin1", null)));
    }

    [Fact]
    public void Ascii_only_text_never_matches()
    {
        Assert.Empty(MojibakeScanner.Scan("public static void Main(string[] args) { return; } // A~ A, ok?"));
    }
}

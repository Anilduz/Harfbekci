// harfbekci-disable: this file contains mojibake samples on purpose.
namespace Harfbekci.Tests;

public class DetectorTests
{
    [Theory]
    [InlineData("tr_cp1252_mojibake.txt")]
    [InlineData("tr_cp1254_mojibake.txt")]
    [InlineData("tr_iso8859_9_mojibake.txt")]
    [InlineData("tr_oem857_console.txt")]
    public void Turkish_mojibake_is_reported_on_every_line(string fixture)
    {
        var findings = Fixtures.Analyze(fixture);
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.Equal(FindingKind.Mojibake, f.Kind));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, findings.Select(f => f.Line).Distinct().Order());
    }

    [Fact]
    public void Clean_turkish_text_has_no_findings()
    {
        Assert.Empty(Fixtures.Analyze("tr_clean.txt"));
    }

    [Fact]
    public void Position_and_suggestion_point_at_the_broken_letters()
    {
        var findings = Fixtures.Analyze("tr_partial_mojibake.cs");
        Assert.Equal(3, findings.Count);
        var first = findings[0];
        Assert.Equal(6, first.Line);
        Assert.Equal(33, first.Column);
        Assert.Equal("Åž", first.Found);
        Assert.Equal("Ş", first.Suggestion);
        Assert.True(first.Confidence >= 0.9);
        Assert.Equal("HB001", first.RuleId);
    }

    [Fact]
    public void Double_encoding_is_its_own_kind()
    {
        var findings = Fixtures.Analyze("tr_double_encoded.txt");
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.Equal(FindingKind.DoubleEncoding, f.Kind));
        Assert.Contains(findings, f => f.Found == "ÃƒÂ¼" && f.Suggestion == "ü");
    }

    [Fact]
    public void Adjacent_broken_letters_are_reported_as_one_run()
    {
        var findings = Analyzer.Analyze("x.txt", Fixtures.Utf8("Ä±Ã§ sorun\n"));
        var f = Assert.Single(findings);
        Assert.Equal("Ä±Ã§", f.Found);
        Assert.Equal("ıç", f.Suggestion);
    }

    [Fact]
    public void Replacement_characters_are_reported_and_not_fixable()
    {
        var findings = Fixtures.Analyze("tr_replacement_char.txt");
        Assert.NotEmpty(findings);
        Assert.All(findings, f =>
        {
            Assert.Equal(FindingKind.ReplacementCharacter, f.Kind);
            Assert.False(f.Fixable);
        });
        Assert.Equal((1, 13), (findings[0].Line, findings[0].Column));
    }

    [Fact]
    public void File_saved_as_windows_1254_is_invalid_utf8_with_a_hint()
    {
        var f = Assert.Single(Fixtures.Analyze("tr_windows1254_saved.txt"));
        Assert.Equal(FindingKind.InvalidUtf8, f.Kind);
        Assert.Contains("windows-1254", f.Message);
        Assert.True(f.Fixable);
        Assert.Equal(1, f.Line);
    }

    [Fact]
    public void Invalid_utf8_location_is_reported_on_the_right_line()
    {
        var bytes = Fixtures.Utf8("satır bir\nsatır iki\n").Concat(new byte[] { 0x61, 0xFD, 0x0A }).ToArray();
        var f = Assert.Single(Analyzer.Analyze("x.txt", bytes), x => x.Kind == FindingKind.InvalidUtf8);
        Assert.Equal(3, f.Line);
        Assert.Equal(2, f.Column);
    }

    [Fact]
    public void Nfd_text_is_reported_per_line()
    {
        var findings = Fixtures.Analyze("tr_nfd.txt");
        Assert.Equal(5, findings.Count);
        Assert.All(findings, f => Assert.Equal(FindingKind.NotNfc, f.Kind));
        Assert.Equal("Ş", findings[0].Suggestion);
    }

    [Fact]
    public void Nfc_check_can_be_turned_off()
    {
        var findings = Analyzer.Analyze("tr_nfd.txt", Fixtures.Bytes("tr_nfd.txt"), options: new AnalyzerOptions { CheckNormalization = false });
        Assert.Empty(findings);
    }

    [Fact]
    public void Smart_quote_mojibake_is_found()
    {
        var findings = Fixtures.Analyze("en_smart_quotes_mojibake.md");
        Assert.Contains(findings, f => f.Found == "â€™" && f.Suggestion == "\u2019");
        Assert.Contains(findings, f => f.Found == "â‚¬" && f.Suggestion == "€");
    }

    [Fact]
    public void Ignore_marker_and_disabled_region_are_respected()
    {
        Assert.Empty(Fixtures.Analyze("suppressed.md"));
    }

    [Fact]
    public void Min_confidence_filters_weak_matches()
    {
        var bytes = Fixtures.Utf8("├╝\n");
        Assert.NotEmpty(Analyzer.Analyze("x.txt", bytes, options: new AnalyzerOptions { MinConfidence = 0.5 }));
        Assert.Empty(Analyzer.Analyze("x.txt", bytes, options: new AnalyzerOptions { MinConfidence = 0.9 }));
    }

    [Fact]
    public void Mojibake_inside_a_word_scores_higher_than_isolated()
    {
        var inWord = MojibakeScanner.Scan("gÃ¼zel").Single();
        var isolated = MojibakeScanner.Scan("a Ã¼ b").Single();
        Assert.True(inWord.Confidence > isolated.Confidence);
    }
}

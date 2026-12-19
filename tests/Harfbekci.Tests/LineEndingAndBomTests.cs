namespace Harfbekci.Tests;

public class LineEndingAndBomTests
{
    private static readonly byte[] Crlf = Fixtures.Utf8("bir\r\niki\r\nüç\r\n");
    private static readonly byte[] Lf = Fixtures.Utf8("bir\niki\nüç\n");

    [Fact]
    public void Counts_line_endings()
    {
        var stats = FileSnapshot.CountLineEndings("a\r\nb\nc\rd");
        Assert.Equal((1, 1, 1), (stats.Lf, stats.CrLf, stats.Cr));
        Assert.Equal(LineEnding.Mixed, stats.Kind);
    }

    [Fact]
    public void Whole_file_crlf_to_lf_is_churn()
    {
        var f = Assert.Single(Analyzer.Analyze("x.txt", Lf, Crlf));
        Assert.Equal(FindingKind.LineEndingChurn, f.Kind);
    }

    [Fact]
    public void Churn_towards_the_editorconfig_setting_is_fine()
    {
        Assert.Empty(Analyzer.Analyze("x.txt", Lf, Crlf, new EditorConfigSettings(null, "lf")));
    }

    [Fact]
    public void Lf_lines_added_to_a_crlf_file_are_reported_with_the_line()
    {
        var edited = Fixtures.Utf8("bir\r\niki\r\nyeni\nüç\r\n");
        var f = Assert.Single(Analyzer.Analyze("x.txt", edited, Crlf));
        Assert.Equal(FindingKind.MixedLineEndings, f.Kind);
        Assert.Equal(3, f.Line);
    }

    [Fact]
    public void Mixed_endings_that_were_already_mixed_are_not_new()
    {
        var mixed = Fixtures.Bytes("tr_mixed_eol.txt");
        Assert.Empty(Analyzer.Analyze("x.txt", mixed, mixed));
    }

    [Fact]
    public void Bom_added_and_removed_are_detected_against_the_baseline()
    {
        var withBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Lf).ToArray();
        Assert.Equal(FindingKind.BomAdded, Assert.Single(Analyzer.Analyze("x.txt", withBom, Lf)).Kind);
        Assert.Equal(FindingKind.BomRemoved, Assert.Single(Analyzer.Analyze("x.txt", Lf, withBom)).Kind);
    }

    [Fact]
    public void Bom_and_eol_mismatch_with_editorconfig_without_baseline()
    {
        var findings = Fixtures.Analyze("tr_bom_crlf.txt", settings: new EditorConfigSettings("utf-8", "lf"));
        Assert.Contains(findings, f => f.Kind == FindingKind.BomMismatch);
        Assert.Contains(findings, f => f.Kind == FindingKind.LineEndingMismatch);
    }

    [Fact]
    public void Line_ending_checks_can_be_disabled()
    {
        var options = new AnalyzerOptions { CheckLineEndings = false };
        Assert.Empty(Analyzer.Analyze("x.txt", Lf, Crlf, options: options));
    }
}

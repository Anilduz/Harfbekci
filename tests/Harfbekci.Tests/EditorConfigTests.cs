namespace Harfbekci.Tests;

public class EditorConfigTests
{
    [Theory]
    [InlineData("*.cs", "src/Program.cs", true)]
    [InlineData("*.cs", "Program.csx", false)]
    [InlineData("*.{cs,md}", "docs/readme.md", true)]
    [InlineData("src/**/*.cs", "src/a/b/C.cs", true)]
    [InlineData("src/*.cs", "src/a/C.cs", false)]
    [InlineData("file[0-9].txt", "file7.txt", true)]
    [InlineData("v{1..3}.txt", "v2.txt", true)]
    [InlineData("v{1..3}.txt", "v4.txt", false)]
    public void Globs_match_like_editorconfig(string glob, string path, bool expected)
    {
        Assert.Equal(expected, EditorConfig.GlobToRegex(glob).IsMatch(path));
    }

    [Fact]
    public void Closer_file_overrides_and_root_stops_the_walk()
    {
        using var dir = new TempDir();
        dir.Write(".editorconfig", "root = true\n[*]\ncharset = utf-8\nend_of_line = lf\n");
        dir.Write("win/.editorconfig", "[*.cmd]\nend_of_line = crlf\n[*.csv]\ncharset = utf-8-bom\n");
        var file = dir.Write("win/run.cmd", "echo\r\n");
        var csv = dir.Write("win/data.csv", "a;b\n");

        var cmd = EditorConfig.Resolve(file);
        Assert.Equal(LineEnding.CrLf, cmd.ExpectedLineEnding);
        Assert.False(cmd.ExpectsBom);
        Assert.True(EditorConfig.Resolve(csv).ExpectsBom);
    }

    [Fact]
    public void Unset_clears_an_inherited_value()
    {
        using var dir = new TempDir();
        dir.Write(".editorconfig", "root = true\n[*]\ncharset = utf-8\n[legacy/**]\ncharset = unset\n");
        var file = dir.Write("legacy/old.txt", "x");
        Assert.Null(EditorConfig.Resolve(file).Charset);
    }

    [Fact]
    public void Latin1_charset_is_treated_as_non_utf8()
    {
        Assert.True(new EditorConfigSettings("latin1", null).IsNonUtf8Charset);
        Assert.False(new EditorConfigSettings("utf-8-bom", null).IsNonUtf8Charset);
    }
}

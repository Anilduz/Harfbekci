// harfbekci-disable: this file contains mojibake samples on purpose.
using System.Text.Json.Nodes;

namespace Harfbekci.Tests;

public class CliTests
{
    private static TempDir CopyFixtures(params string[] names)
    {
        var dir = new TempDir();
        foreach (var n in names)
        {
            dir.Write(n, Fixtures.Bytes(n));
        }

        return dir;
    }

    [Fact]
    public void Check_exit_code_is_1_with_findings_and_0_when_clean()
    {
        using var dir = CopyFixtures("tr_clean.txt", "tr_cp1252_mojibake.txt");
        Assert.Equal(1, Cli.Run(dir.Path, "check").Code);
        Assert.Equal(0, Cli.Run(dir.Path, "check", "tr_clean.txt").Code);
    }

    [Fact]
    public void Exclude_skips_paths()
    {
        using var dir = CopyFixtures("tr_cp1252_mojibake.txt");
        Assert.Equal(0, Cli.Run(dir.Path, "check", "--exclude", "*.txt").Code);
    }

    [Fact]
    public void Fix_is_a_dry_run_unless_write_is_given()
    {
        using var dir = CopyFixtures("tr_cp1254_mojibake.txt");
        var before = dir.Read("tr_cp1254_mojibake.txt");
        var (code, output, _) = Cli.Run(dir.Path, "fix");
        Assert.Equal(1, code);
        Assert.Contains("--write", output);
        Assert.Equal(before, dir.Read("tr_cp1254_mojibake.txt"));

        Assert.Equal(0, Cli.Run(dir.Path, "fix", "--write").Code);
        Assert.Equal(Fixtures.Bytes("tr_clean.txt"), dir.Read("tr_cp1254_mojibake.txt"));
    }

    [Fact]
    public void Json_format_is_machine_readable()
    {
        using var dir = CopyFixtures("tr_partial_mojibake.cs");
        var (_, output, _) = Cli.Run(dir.Path, "check", "--format", "json");
        var root = JsonNode.Parse(output)!;
        Assert.Equal(1, root["filesChecked"]!.GetValue<int>());
        Assert.Equal("HB001", root["findings"]![0]!["ruleId"]!.GetValue<string>());
        Assert.Equal("Ş", root["findings"]![0]!["suggestion"]!.GetValue<string>());
    }

    [Fact]
    public void Sarif_output_follows_2_1_0()
    {
        using var dir = CopyFixtures("tr_cp1252_mojibake.txt");
        Cli.Run(dir.Path, "check", "--sarif", "out.sarif");
        var sarif = JsonNode.Parse(File.ReadAllText(dir.File("out.sarif")))!;
        Assert.Equal("2.1.0", sarif["version"]!.GetValue<string>());
        var run = sarif["runs"]![0]!;
        Assert.Equal("harfbekci", run["tool"]!["driver"]!["name"]!.GetValue<string>());
        var loc = run["results"]![0]!["locations"]![0]!["physicalLocation"]!;
        Assert.Equal("tr_cp1252_mojibake.txt", loc["artifactLocation"]!["uri"]!.GetValue<string>());
        Assert.Equal(1, loc["region"]!["startLine"]!.GetValue<int>());
        Assert.Equal(Rules.All.Count, run["tool"]!["driver"]!["rules"]!.AsArray().Count);
    }

    [Fact]
    public void Hook_command_reads_stdin()
    {
        using var dir = CopyFixtures("tr_cp1252_mojibake.txt");
        var input = new JsonObject
        {
            ["cwd"] = dir.Path,
            ["hook_event_name"] = "PostToolUse",
            ["tool_name"] = "Write",
            ["tool_input"] = new JsonObject { ["file_path"] = "tr_cp1252_mojibake.txt" },
            ["tool_response"] = new JsonObject(),
        }.ToJsonString();
        var (code, output, _) = Cli.RunWithStdin(dir.Path, input, "hook", "claude", "--mode", "block");
        Assert.Equal(0, code);
        Assert.Equal("block", JsonNode.Parse(output)!["decision"]!.GetValue<string>());
    }

    [Fact]
    public void Turkish_messages_with_lang_tr()
    {
        using var dir = CopyFixtures("tr_cp1252_mojibake.txt");
        try
        {
            var (_, output, _) = Cli.Run(dir.Path, "check", "--lang", "tr");
            Assert.Contains("aslında", output);
            Assert.Contains("güven", output);
        }
        finally
        {
            Messages.Language = "en";
        }
    }

    [Fact]
    public void Explain_decodes_a_string()
    {
        var (code, output, _) = Cli.Run(Path.GetTempPath(), "explain", "gÃ¼zel");
        Assert.Equal(1, code);
        Assert.Contains("→ güzel", output);
    }

    [Fact]
    public void Install_pre_commit_writes_an_executable_hook_and_refuses_to_overwrite()
    {
        using var repo = new TempRepo();
        Assert.Equal(0, Cli.Run(repo.Path, "install", "pre-commit").Code);
        var hook = Path.Combine(repo.Path, ".git", "hooks", "pre-commit");
        Assert.Contains("harfbekci check --staged", File.ReadAllText(hook));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(hook).HasFlag(UnixFileMode.UserExecute));
        }

        Assert.Equal(2, Cli.Run(repo.Path, "install", "pre-commit").Code);
        Assert.Equal(0, Cli.Run(repo.Path, "install", "pre-commit", "--force").Code);
    }

    [Fact]
    public void Install_claude_creates_settings_file()
    {
        using var dir = new TempDir();
        Assert.Equal(0, Cli.Run(dir.Path, "install", "claude").Code);
        var json = JsonNode.Parse(File.ReadAllText(dir.File(".claude/settings.json")))!;
        Assert.Equal("harfbekci hook claude --mode fix", json["hooks"]!["PostToolUse"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
    }

    [Fact]
    public void Wrap_checks_only_what_the_command_changed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = new TempRepo();
        repo.Write("a.txt", "temiz\n");
        repo.Commit();
        repo.Write("dirty-before.txt", "Ã¼ önceden vardı\n");
        var (code, output, _) = Cli.Run(repo.Path, "wrap", "--", "sh", "-c", "printf 'yeni ÅŸey\\n' > agent.txt");
        Assert.Equal(1, code);
        Assert.Contains("agent.txt", output);
        Assert.DoesNotContain("dirty-before.txt", output);
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("check --bogus")]
    [InlineData("check --format")]
    public void Usage_errors_exit_2(string args)
    {
        Assert.Equal(2, Cli.Run(Path.GetTempPath(), args.Split(' ')).Code);
    }

    [Fact]
    public void Help_lists_the_commands()
    {
        var (code, output, _) = Cli.Run(Path.GetTempPath(), "--help");
        Assert.Equal(0, code);
        Assert.Contains("hook claude", output);
        Assert.Contains("restore", output);
    }
}

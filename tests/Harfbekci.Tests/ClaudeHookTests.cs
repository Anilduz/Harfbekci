// harfbekci-disable: this file contains mojibake samples on purpose.
using System.Text;
using System.Text.Json.Nodes;

namespace Harfbekci.Tests;

public class ClaudeHookTests
{
    private static string Input(string tool, string filePath, string cwd, JsonNode? response = null) => new JsonObject
    {
        ["session_id"] = "test",
        ["cwd"] = cwd,
        ["hook_event_name"] = "PostToolUse",
        ["tool_name"] = tool,
        ["tool_input"] = new JsonObject { ["file_path"] = filePath, ["content"] = "..." },
        ["tool_response"] = response ?? new JsonObject { ["filePath"] = filePath, ["type"] = "update" },
        ["tool_use_id"] = "toolu_test",
    }.ToJsonString();

    [Fact]
    public void Clean_edit_produces_no_output()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "Türkçe metin\n");
        var r = ClaudeHook.Run(Input("Write", file, dir.Path), HookMode.Fix);
        Assert.Equal(0, r.ExitCode);
        Assert.Null(r.Stdout);
    }

    [Fact]
    public void Fix_mode_repairs_the_file_and_tells_claude_to_reread()
    {
        using var dir = new TempDir();
        dir.Write("a.txt", "GeÃ§ersiz ÅŸifre\n");
        var r = ClaudeHook.Run(Input("Edit", "a.txt", dir.Path), HookMode.Fix);

        Assert.Equal(0, r.ExitCode);
        Assert.Equal("Geçersiz şifre\n", Encoding.UTF8.GetString(dir.Read("a.txt")));
        var json = JsonNode.Parse(r.Stdout!)!;
        Assert.Null(json["decision"]);
        Assert.Equal("PostToolUse", json["hookSpecificOutput"]!["hookEventName"]!.GetValue<string>());
        Assert.Contains("Read it again", json["hookSpecificOutput"]!["additionalContext"]!.GetValue<string>());
    }

    [Fact]
    public void Block_mode_leaves_the_file_and_returns_decision_block()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "GeÃ§ersiz\n");
        var r = ClaudeHook.Run(Input("Write", file, dir.Path), HookMode.Block);

        Assert.Equal("GeÃ§ersiz\n", Encoding.UTF8.GetString(dir.Read("a.txt")));
        var json = JsonNode.Parse(r.Stdout!)!;
        Assert.Equal("block", json["decision"]!.GetValue<string>());
        Assert.Contains("line 1", json["reason"]!.GetValue<string>());
        Assert.Contains("ç", json["reason"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void Unfixable_replacement_characters_block_even_in_fix_mode()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "Geçersiz \uFFFDifre\n");
        var json = JsonNode.Parse(ClaudeHook.Run(Input("MultiEdit", file, dir.Path), HookMode.Fix).Stdout!)!;
        Assert.Equal("block", json["decision"]!.GetValue<string>());
        Assert.Contains("U+FFFD", json["reason"]!.GetValue<string>());
    }

    [Fact]
    public void Warn_mode_only_adds_context()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "Ã¶rnek\n");
        var json = JsonNode.Parse(ClaudeHook.Run(Input("Edit", file, dir.Path), HookMode.Warn).Stdout!)!;
        Assert.Null(json["decision"]);
        Assert.NotNull(json["hookSpecificOutput"]!["additionalContext"]);
    }

    [Theory]
    [InlineData("Bash")]
    [InlineData("Read")]
    [InlineData("NotebookEdit")]
    public void Other_tools_are_ignored(string tool)
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "Ã¶rnek\n");
        Assert.Null(ClaudeHook.Run(Input(tool, file, dir.Path), HookMode.Fix).Stdout);
    }

    [Fact]
    public void Failed_tool_calls_are_ignored()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", "Ã¶rnek\n");
        Assert.Null(ClaudeHook.Run(Input("Edit", file, dir.Path, JsonValue.Create("String not found")), HookMode.Fix).Stdout);
    }

    [Fact]
    public void Invalid_json_is_a_non_blocking_error()
    {
        var r = ClaudeHook.Run("{not json", HookMode.Fix);
        Assert.Equal(1, r.ExitCode);
        Assert.NotNull(r.Stderr);
    }

    [Fact]
    public void In_a_repo_only_corruption_added_by_the_edit_counts()
    {
        using var repo = new TempRepo();
        repo.Write("doc.md", "Örnek bozulma: Ã¼\n");
        repo.Commit();
        repo.Write("doc.md", "Örnek bozulma: Ã¼\nYeni paragraf, temiz.\n");
        Assert.Null(ClaudeHook.Run(Input("Edit", repo.FullPath("doc.md"), repo.Path), HookMode.Fix).Stdout);
    }

    [Fact]
    public void Hook_restores_crlf_and_bom_from_head()
    {
        using var repo = new TempRepo();
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a\r\nb\r\n")).ToArray();
        repo.Write("w.cs", original);
        repo.Commit();
        repo.Write("w.cs", "a\nb\n");
        ClaudeHook.Run(Input("Write", repo.FullPath("w.cs"), repo.Path), HookMode.Fix);
        Assert.Equal(original, repo.Read("w.cs"));
    }

    [Fact]
    public void Settings_installer_adds_the_hook_once_and_keeps_other_settings()
    {
        const string existing = """{ "permissions": { "allow": ["Bash(ls)"] }, "hooks": { "PreToolUse": [] } }""";
        var (json, changed) = ClaudeHook.AddToSettings(existing, "harfbekci hook claude");
        Assert.True(changed);
        var root = JsonNode.Parse(json)!;
        Assert.Equal("Bash(ls)", root["permissions"]!["allow"]![0]!.GetValue<string>());
        var entry = root["hooks"]!["PostToolUse"]![0]!;
        Assert.Equal("Write|Edit|MultiEdit", entry["matcher"]!.GetValue<string>());
        Assert.Equal("command", entry["hooks"]![0]!["type"]!.GetValue<string>());

        var (_, again) = ClaudeHook.AddToSettings(json, "harfbekci hook claude");
        Assert.False(again);
    }
}

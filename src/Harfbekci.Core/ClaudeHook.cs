using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Harfbekci;

public enum HookMode
{
    /// <summary>Repair what can be repaired, block (tell Claude) about the rest. Default.</summary>
    Fix,

    /// <summary>Never touch the file; tell Claude what is wrong so it rewrites the lines itself.</summary>
    Block,

    /// <summary>Only add a note to Claude's context.</summary>
    Warn,
}

public sealed record HookResult(int ExitCode, string? Stdout, string? Stderr = null);

/// <summary>
/// Claude Code PostToolUse hook. Reads the hook's JSON from stdin (tool_name, tool_input.file_path, cwd ...)
/// and answers with the PostToolUse decision fields documented at https://code.claude.com/docs/en/hooks:
/// <c>decision: "block"</c> + <c>reason</c>, and <c>hookSpecificOutput.additionalContext</c>.
/// The file is compared with its HEAD version, so only corruption the edit introduced is reported.
/// </summary>
public static class ClaudeHook
{
    public static readonly string[] FileTools = ["Write", "Edit", "MultiEdit"];

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static HookResult Run(string stdinJson, HookMode mode, AnalyzerOptions? options = null)
    {
        options ??= AnalyzerOptions.Default;
        JsonNode? input;
        try
        {
            input = JsonNode.Parse(stdinJson);
        }
        catch (JsonException ex)
        {
            // Exit codes other than 0/2 are non-blocking errors: never break the agent because of us.
            return new HookResult(1, null, "harfbekci: invalid hook input: " + ex.Message);
        }

        var tool = input?["tool_name"]?.GetValue<string>();
        if (tool is null || !FileTools.Contains(tool))
        {
            return new HookResult(0, null);
        }

        if (input?["tool_response"] is JsonValue)
        {
            // A failed call: tool_response is the error text.
            return new HookResult(0, null);
        }

        var filePath = input?["tool_input"]?["file_path"]?.GetValue<string>();
        if (string.IsNullOrEmpty(filePath))
        {
            return new HookResult(0, null);
        }

        var cwd = input?["cwd"]?.GetValue<string>() ?? Directory.GetCurrentDirectory();
        var full = Path.GetFullPath(filePath, cwd);
        if (!File.Exists(full) || FileSnapshot.LooksBinaryByName(full))
        {
            return new HookResult(0, null);
        }

        var bytes = File.ReadAllBytes(full);
        var baseline = Baseline(full);
        var settings = EditorConfig.Resolve(full);
        var display = Path.GetRelativePath(cwd, full).Replace('\\', '/');
        var findings = Analyzer.Analyze(display, bytes, baseline, settings, options);
        if (findings.Count == 0)
        {
            return new HookResult(0, null);
        }

        switch (mode)
        {
            case HookMode.Warn:
                return Respond(decisionReason: null, context: Describe(display, findings, fixedActions: null));
            case HookMode.Block:
                return Respond(BlockReason(display, findings, fixedSomething: false), null);
        }

        var result = Fixer.Fix(display, bytes, baseline, settings, options);
        if (result.Changed)
        {
            File.WriteAllBytes(full, result.Output);
        }

        if (result.Remaining.Count == 0)
        {
            return Respond(null, Describe(display, findings, result.Actions));
        }

        return Respond(BlockReason(display, result.Remaining, result.Changed), result.Changed ? Describe(display, findings, result.Actions) : null);
    }

    private static byte[]? Baseline(string fullPath)
    {
        try
        {
            var repo = GitRepo.Discover(Path.GetDirectoryName(fullPath)!);
            if (repo is null || !repo.HasCommit())
            {
                return null;
            }

            var rel = repo.RelativePath(fullPath);
            return repo.ExistsAt("HEAD", rel) ? repo.Show("HEAD", rel, asCheckedOut: true) : null;
        }
        catch (GitException)
        {
            return null;
        }
    }

    private static string Describe(string path, IReadOnlyList<Finding> findings, IReadOnlyList<string>? fixedActions)
    {
        var sb = new StringBuilder();
        if (fixedActions is { Count: > 0 })
        {
            sb.Append($"harfbekci repaired {path} after your edit: {string.Join("; ", fixedActions)}. ");
            sb.Append("The file on disk changed, so Read it again before the next Edit. ");
            sb.Append("Write non-ASCII text (Turkish ç ğ ı İ ö ş ü) as UTF-8 directly; do not route it through shell redirects or PowerShell without -Encoding utf8.");
        }
        else
        {
            sb.Append($"harfbekci found encoding problems in {path}:\n");
            AppendList(sb, findings);
        }

        return sb.ToString();
    }

    private static string BlockReason(string path, IReadOnlyList<Finding> findings, bool fixedSomething)
    {
        var sb = new StringBuilder();
        sb.Append($"harfbekci: your edit left corrupted text in {path}");
        sb.Append(fixedSomething ? " (some of it was repaired automatically; Read the file again first):\n" : ":\n");
        AppendList(sb, findings);
        sb.Append("Rewrite these lines with the correct characters (UTF-8). For U+FFFD the original letter is gone: take it from the surrounding text, git history or ask the user. ");
        sb.Append("Keep the file's original BOM and line endings.");
        if (!fixedSomething)
        {
            sb.Append($" `harfbekci fix --write {path}` repairs mojibake, BOM and line endings automatically.");
        }

        return sb.ToString();
    }

    private static void AppendList(StringBuilder sb, IReadOnlyList<Finding> findings)
    {
        foreach (var f in findings.Take(20))
        {
            sb.Append($"- line {f.Line}, col {f.Column}: {f.Message}\n");
        }

        if (findings.Count > 20)
        {
            sb.Append($"- ... and {findings.Count - 20} more\n");
        }
    }

    private static HookResult Respond(string? decisionReason, string? context)
    {
        var output = new JsonObject();
        if (decisionReason is not null)
        {
            output["decision"] = "block";
            output["reason"] = decisionReason;
        }

        if (context is not null)
        {
            output["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PostToolUse",
                ["additionalContext"] = context,
            };
        }

        return new HookResult(0, output.ToJsonString(Json));
    }

    /// <summary>Adds the harfbekci PostToolUse hook to a Claude Code settings file (creating it if needed). Idempotent.</summary>
    public static (string Json, bool Changed) AddToSettings(string? existingJson, string command)
    {
        var root = string.IsNullOrWhiteSpace(existingJson)
            ? new JsonObject()
            : JsonNode.Parse(existingJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })?.AsObject()
              ?? new JsonObject();
        var hooks = root["hooks"] as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        var post = hooks["PostToolUse"] as JsonArray ?? new JsonArray();
        hooks["PostToolUse"] = post;

        var already = post.OfType<JsonObject>()
            .SelectMany(m => (m["hooks"] as JsonArray)?.OfType<JsonObject>() ?? [])
            .Any(h => h["command"]?.GetValue<string>()?.Contains("harfbekci", StringComparison.Ordinal) == true);
        if (already)
        {
            return (root.ToJsonString(new JsonSerializerOptions(Json) { WriteIndented = true }), false);
        }

        post.Add(new JsonObject
        {
            ["matcher"] = "Write|Edit|MultiEdit",
            ["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "command",
                ["command"] = command,
                ["timeout"] = 30,
            }),
        });
        return (root.ToJsonString(new JsonSerializerOptions(Json) { WriteIndented = true }), true);
    }
}

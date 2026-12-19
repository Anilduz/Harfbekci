using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace Harfbekci.Cli;

internal static class CliApp
{
    public const int Ok = 0;
    public const int Problems = 1;
    public const int UsageError = 2;

    public static int Run(string[] args, TextReader stdin, TextWriter stdout, TextWriter stderr, string cwd)
    {
        EncodingSupport.EnsureRegistered();
        CliArgs a;
        try
        {
            a = CliArgs.Parse(args);
        }
        catch (ArgumentException ex)
        {
            stderr.WriteLine("harfbekci: " + ex.Message);
            stderr.WriteLine(Messages.T("Run 'harfbekci --help' for usage.", "Kullanım için 'harfbekci --help'."));
            return UsageError;
        }

        if (a.Get("lang") is { } lang)
        {
            Messages.Language = lang.StartsWith("tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
        }

        try
        {
            return a.Command switch
            {
                "check" => Check(a, stdout, stderr, cwd),
                "fix" => Fix(a, stdout, cwd, restore: false),
                "restore" => Fix(a, stdout, cwd, restore: true),
                "hook" => Hook(a, stdin, stdout, stderr),
                "install" => Install(a, stdout, stderr, cwd),
                "wrap" => Wrap(a, stdout, stderr, cwd),
                "explain" => Explain(a, stdout),
                "version" or "--version" => Write(stdout, typeof(CliApp).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"),
                "help" or "--help" or "-h" or "" => Write(stdout, Help),
                _ => Fail(stderr, Messages.T($"unknown command '{a.Command}'", $"bilinmeyen komut '{a.Command}'")),
            };
        }
        catch (Exception ex) when (ex is GitException or FileNotFoundException or ArgumentException or IOException)
        {
            stderr.WriteLine("harfbekci: " + ex.Message);
            return UsageError;
        }
    }

    private static int Write(TextWriter w, string s)
    {
        w.WriteLine(s);
        return Ok;
    }

    private static int Fail(TextWriter w, string s)
    {
        w.WriteLine("harfbekci: " + s);
        return UsageError;
    }

    private static ScanRequest Request(CliArgs a, string cwd, DiffMode defaultMode = DiffMode.None)
    {
        var mode = a.Has("staged") ? DiffMode.Staged : a.Get("base") is not null ? DiffMode.Base : defaultMode;
        var options = new AnalyzerOptions
        {
            MinConfidence = a.Get("min-confidence") is { } mc ? double.Parse(mc, CultureInfo.InvariantCulture) : 0.5,
            LegacyCodePage = a.Get("legacy-encoding") is { } le
                ? (EncodingSupport.Parse(le) ?? throw new ArgumentException(Messages.T($"unknown encoding '{le}'", $"bilinmeyen kodlama '{le}'"))).CodePage
                : 1254,
            CheckNormalization = !a.Has("no-nfc"),
            CheckLineEndings = !a.Has("no-eol"),
        };
        return new ScanRequest
        {
            Paths = a.Positionals,
            Mode = mode,
            BaseRef = a.Get("base") ?? "HEAD",
            Excludes = a.GetAll("exclude"),
            IncludeUntracked = !a.Has("no-untracked"),
            Options = options,
            WorkingDirectory = cwd,
        };
    }

    private static int Check(CliArgs a, TextWriter stdout, TextWriter stderr, string cwd)
    {
        var request = Request(a, cwd);
        var findings = new List<Finding>();
        var count = 0;
        foreach (var t in Workspace.Targets(request))
        {
            count++;
            findings.AddRange(Analyzer.Analyze(t.DisplayPath, t.Bytes, t.Baseline, EditorConfig.Resolve(t.FullPath), request.Options));
        }

        var format = a.Get("format") ?? "text";
        var report = format switch
        {
            "text" => Reporting.Text(findings, count),
            "json" => Reporting.Json(findings, count),
            "sarif" => Reporting.Sarif(findings),
            _ => throw new ArgumentException(Messages.T($"unknown format '{format}'", $"bilinmeyen biçim '{format}'")),
        };

        if (a.Get("output") is { } output)
        {
            File.WriteAllText(Path.GetFullPath(output, cwd), report);
            if (format != "text")
            {
                stdout.Write(Reporting.Text(findings, count));
            }
        }
        else
        {
            stdout.Write(report);
        }

        if (a.Get("sarif") is { } sarifPath)
        {
            File.WriteAllText(Path.GetFullPath(sarifPath, cwd), Reporting.Sarif(findings));
        }

        if (findings.Count > 0 && request.Mode != DiffMode.None)
        {
            stderr.WriteLine(Messages.T(
                "Fix with: harfbekci restore " + (request.Mode == DiffMode.Staged ? "--staged" : "--base " + request.BaseRef) + " --write",
                "Düzeltmek için: harfbekci restore " + (request.Mode == DiffMode.Staged ? "--staged" : "--base " + request.BaseRef) + " --write"));
        }

        return findings.Count > 0 ? Problems : Ok;
    }

    private static int Fix(CliArgs a, TextWriter stdout, string cwd, bool restore)
    {
        var request = Request(a, cwd, restore ? DiffMode.Base : DiffMode.None);
        if (request.Mode == DiffMode.Staged)
        {
            // Repair the working-tree copy against HEAD; the user re-stages it.
            request = request with { Mode = DiffMode.Base, BaseRef = "HEAD", IncludeUntracked = false };
        }

        var write = a.Has("write");
        var results = Workspace.Fix(request, write, normalize: !a.Has("no-nfc"));
        var unfixable = 0;
        foreach (var (target, result) in results)
        {
            if (result.Changed)
            {
                var verb = write ? Messages.T("fixed", "düzeltildi") : Messages.T("would fix", "düzeltilecek");
                stdout.WriteLine($"{target.DisplayPath}: {verb}: {string.Join("; ", result.Actions)}");
            }

            foreach (var f in result.Remaining)
            {
                unfixable++;
                stdout.WriteLine($"{f.Path}:{f.Line}:{f.Column}: {f.RuleId} {Messages.T("needs manual repair", "elle düzeltilmeli")}: {f.Message}");
            }
        }

        var changed = results.Count(r => r.Result.Changed);
        if (changed == 0 && unfixable == 0)
        {
            stdout.WriteLine(Messages.T("harfbekci: nothing to fix.", "harfbekci: düzeltilecek bir şey yok."));
            return Ok;
        }

        if (!write && changed > 0)
        {
            stdout.WriteLine(Messages.T($"Dry run: {changed} file(s) would change. Add --write to apply.",
                $"Deneme modu: {changed} dosya değişecek. Uygulamak için --write ekleyin."));
            return Problems;
        }

        if (write && request.Mode != DiffMode.None && changed > 0)
        {
            stdout.WriteLine(Messages.T("Review with 'git diff', then 'git add' the files again.", "'git diff' ile kontrol edip dosyaları yeniden 'git add' yapın."));
        }

        return unfixable > 0 ? Problems : Ok;
    }

    private static int Hook(CliArgs a, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        var target = a.Positionals.FirstOrDefault() ?? "claude";
        if (target != "claude")
        {
            return Fail(stderr, Messages.T("only 'hook claude' is built in; for other agents use 'wrap' or the pre-commit hook.",
                "yalnızca 'hook claude' yerleşik; diğer ajanlar için 'wrap' ya da pre-commit kancasını kullanın."));
        }

        var mode = (a.Get("mode") ?? "fix") switch
        {
            "fix" => HookMode.Fix,
            "block" => HookMode.Block,
            "warn" => HookMode.Warn,
            var m => throw new ArgumentException($"unknown hook mode '{m}'"),
        };
        var result = ClaudeHook.Run(stdin.ReadToEnd(), mode);
        if (result.Stdout is not null) stdout.WriteLine(result.Stdout);
        if (result.Stderr is not null) stderr.WriteLine(result.Stderr);
        return result.ExitCode;
    }

    internal const string PreCommitScript = """
        #!/bin/sh
        # harfbekci pre-commit hook: blocks commits that introduce mojibake, U+FFFD,
        # BOM changes or line-ending churn. Skip once with: git commit --no-verify
        if command -v harfbekci >/dev/null 2>&1; then
          harfbekci check --staged
        elif command -v dotnet >/dev/null 2>&1 && dotnet tool list -g 2>/dev/null | grep -qi '^harfbekci '; then
          dotnet harfbekci check --staged
        else
          echo "harfbekci not installed (dotnet tool install -g Harfbekci); skipping encoding check." >&2
          exit 0
        fi

        """;

    private static int Install(CliArgs a, TextWriter stdout, TextWriter stderr, string cwd)
    {
        var what = a.Positionals.FirstOrDefault();
        switch (what)
        {
            case "pre-commit":
            {
                var repo = GitRepo.Discover(cwd) ?? throw new GitException(Messages.T("Not inside a git repository.", "Bir git deposunun içinde değilsiniz."));
                var hooksDir = GitRepo.Run(repo.Root, "rev-parse", "--git-path", "hooks");
                var dir = Path.GetFullPath(System.Text.Encoding.UTF8.GetString(hooksDir.Stdout).Trim(), repo.Root);
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "pre-commit");
                if (File.Exists(file) && !a.Has("force"))
                {
                    return Fail(stderr, Messages.T($"{file} already exists; use --force to overwrite.", $"{file} zaten var; üzerine yazmak için --force."));
                }

                File.WriteAllText(file, PreCommitScript.ReplaceLineEndings("\n"));
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }

                stdout.WriteLine(Messages.T($"Installed {file}", $"Kuruldu: {file}"));
                return Ok;
            }

            case "claude":
            {
                var settings = a.Get("settings") ?? Path.Combine(cwd, ".claude", "settings.json");
                var command = a.Get("command") ?? "harfbekci hook claude --mode " + (a.Get("mode") ?? "fix");
                var existing = File.Exists(settings) ? File.ReadAllText(settings) : null;
                var (json, changed) = ClaudeHook.AddToSettings(existing, command);
                if (!changed)
                {
                    stdout.WriteLine(Messages.T($"{settings} already has a harfbekci hook.", $"{settings} içinde harfbekci kancası zaten var."));
                    return Ok;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settings))!);
                File.WriteAllText(settings, json + "\n");
                stdout.WriteLine(Messages.T($"Added PostToolUse hook to {settings}", $"PostToolUse kancası eklendi: {settings}"));
                return Ok;
            }

            default:
                return Fail(stderr, "usage: harfbekci install pre-commit|claude");
        }
    }

    private static int Wrap(CliArgs a, TextWriter stdout, TextWriter stderr, string cwd)
    {
        if (a.Passthrough.Count == 0)
        {
            return Fail(stderr, "usage: harfbekci wrap [--fix] -- <command> [args...]");
        }

        var repo = GitRepo.Discover(cwd) ?? throw new GitException(Messages.T("Not inside a git repository.", "Bir git deposunun içinde değilsiniz."));
        var before = DirtyFiles(repo);

        var psi = new ProcessStartInfo(a.Passthrough[0]) { WorkingDirectory = cwd, UseShellExecute = false };
        foreach (var arg in a.Passthrough.Skip(1)) psi.ArgumentList.Add(arg);
        int childExit;
        using (var child = Process.Start(psi) ?? throw new IOException("could not start " + a.Passthrough[0]))
        {
            child.WaitForExit();
            childExit = child.ExitCode;
        }

        var after = DirtyFiles(repo);
        var request = Request(a, cwd);
        var findings = new List<Finding>();
        var fixedFiles = 0;
        foreach (var (path, (hash, _)) in after)
        {
            if (before.TryGetValue(path, out var prev) && prev.Hash == hash)
            {
                continue;
            }

            var full = repo.FullPath(path);
            if (!File.Exists(full) || FileSnapshot.LooksBinaryByName(full))
            {
                continue;
            }

            // Baseline: the file as it was before the agent ran, or HEAD if it was clean.
            var baseline = prev.Bytes ?? (repo.HasCommit() && repo.ExistsAt("HEAD", path) ? repo.Show("HEAD", path, asCheckedOut: true) : null);
            var bytes = File.ReadAllBytes(full);
            var settings = EditorConfig.Resolve(full);
            if (a.Has("fix"))
            {
                var r = Fixer.Fix(path, bytes, baseline, settings, request.Options);
                if (r.Changed)
                {
                    File.WriteAllBytes(full, r.Output);
                    fixedFiles++;
                    stdout.WriteLine($"{path}: {Messages.T("fixed", "düzeltildi")}: {string.Join("; ", r.Actions)}");
                }

                findings.AddRange(r.Remaining);
            }
            else
            {
                findings.AddRange(Analyzer.Analyze(path, bytes, baseline, settings, request.Options));
            }
        }

        stdout.Write(Reporting.Text(findings, after.Count));
        return childExit != 0 ? childExit : findings.Count > 0 ? Problems : Ok;
    }

    private static Dictionary<string, (string Hash, byte[]? Bytes)> DirtyFiles(GitRepo repo)
    {
        var map = new Dictionary<string, (string, byte[]?)>(StringComparer.Ordinal);
        var changes = repo.HasCommit() ? repo.ChangesSince("HEAD", includeUntracked: true) : repo.ChangesSince(EmptyTreeRef, includeUntracked: true);
        foreach (var c in changes)
        {
            var full = repo.FullPath(c.Path);
            if (!File.Exists(full) || new FileInfo(full).Length > 5 * 1024 * 1024)
            {
                continue;
            }

            var bytes = File.ReadAllBytes(full);
            map[c.Path] = (Convert.ToHexString(SHA256.HashData(bytes)), bytes);
        }

        return map;
    }

    private const string EmptyTreeRef = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    private static int Explain(CliArgs a, TextWriter stdout)
    {
        var text = string.Join(' ', a.Positionals);
        var matches = MojibakeScanner.Scan(text);
        var (repaired, count, passes) = MojibakeScanner.Repair(text, 0);
        foreach (var m in matches)
        {
            stdout.WriteLine($"\"{m.Entry.Corrupted}\" → \"{m.Entry.Original}\" (U+{(int)m.Entry.Original[0]:X4}, UTF-8 {Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(m.Entry.Original))} {Messages.T("read as", "→")} {m.Entry.CodePageName}) {Messages.T("confidence", "güven")} {m.Confidence.ToString("0.00", CultureInfo.InvariantCulture)}");
        }

        stdout.WriteLine(count == 0
            ? Messages.T("No mojibake found.", "Bozuk karakter bulunamadı.")
            : $"{text}\n→ {repaired}" + (passes > 1 ? Messages.T($"  ({passes} layers of encoding)", $"  ({passes} kat kodlama)") : ""));
        return count == 0 ? Ok : Problems;
    }

    internal const string Help = """
        harfbekci - catches the encoding damage AI coding agents leave behind
                    (yapay zekâ ajanlarının bozduğu Türkçe karakterlerin bekçisi)

        Usage:
          harfbekci check [paths...] [--staged | --base <ref>] [options]
          harfbekci fix [paths...] [--write]           repair files (dry run without --write)
          harfbekci restore [--staged | --base <ref>] [--write]
                                                       undo new corruption in changed files,
                                                       restoring the baseline's BOM and line endings
          harfbekci hook claude [--mode fix|block|warn]
                                                       Claude Code PostToolUse hook (reads JSON on stdin)
          harfbekci install pre-commit [--force]       install a git pre-commit hook
          harfbekci install claude [--settings <file>] add the hook to .claude/settings.json
          harfbekci wrap [--fix] -- <command...>       run an agent CLI, then check what it changed
          harfbekci explain <text>                     decode a mojibake string, e.g. "gÃ¼zel"

        Options:
          --staged                 only staged changes, compared with HEAD
          --base <ref>             working tree compared with merge-base(<ref>, HEAD)
          --format text|json|sarif report format (default text)
          --output <file>          write the report to a file
          --sarif <file>           also write a SARIF report
          --min-confidence <0-1>   ignore weaker mojibake matches (default 0.5)
          --exclude <glob>         skip paths (repeatable), e.g. --exclude "tests/**/fixtures/**"
          --legacy-encoding <name> code page for non-UTF-8 files (default windows-1254)
          --no-nfc                 do not check/normalize Unicode NFC
          --no-eol                 do not check/rewrite line endings
          --no-untracked           with --base, ignore untracked files
          --lang tr|en             message language (or HARFBEKCI_LANG=tr)

        Exit codes: 0 clean, 1 problems found / would change, 2 usage or git error.
        Suppress: a line containing "harfbekci-ignore", or a block between
        "harfbekci-disable" and "harfbekci-enable".
        """;
}

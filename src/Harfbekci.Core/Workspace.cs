using System.Text.RegularExpressions;

namespace Harfbekci;

public enum DiffMode { None, Staged, Base }

public sealed record ScanRequest
{
    public IReadOnlyList<string> Paths { get; init; } = [];
    public DiffMode Mode { get; init; } = DiffMode.None;
    public string? BaseRef { get; init; }
    public IReadOnlyList<string> Excludes { get; init; } = [];
    public bool IncludeUntracked { get; init; } = true;
    public AnalyzerOptions Options { get; init; } = AnalyzerOptions.Default;
    public string WorkingDirectory { get; init; } = Directory.GetCurrentDirectory();
    public long MaxFileBytes { get; init; } = 5 * 1024 * 1024;
}

/// <summary>A file to inspect: display path, where it lives on disk, current bytes and the baseline bytes.</summary>
public sealed record ScanTarget(string DisplayPath, string FullPath, byte[] Bytes, byte[]? Baseline);

/// <summary>Turns a <see cref="ScanRequest"/> into files (+ baselines) and runs the analyzer/fixer over them.</summary>
public static class Workspace
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", "bin", "obj", "node_modules", ".vs", ".idea", "packages", "TestResults",
    };

    public static IEnumerable<ScanTarget> Targets(ScanRequest request)
    {
        var excludes = request.Excludes.Select(EditorConfig.GlobToRegex).ToList();
        return request.Mode == DiffMode.None ? PlainTargets(request, excludes) : DiffTargets(request, excludes);
    }

    public static List<Finding> Check(ScanRequest request)
    {
        var findings = new List<Finding>();
        foreach (var t in Targets(request))
        {
            findings.AddRange(Analyzer.Analyze(t.DisplayPath, t.Bytes, t.Baseline, EditorConfig.Resolve(t.FullPath), request.Options));
        }

        return findings;
    }

    public static List<(ScanTarget Target, FixResult Result)> Fix(ScanRequest request, bool write, bool normalize = true)
    {
        var results = new List<(ScanTarget, FixResult)>();
        foreach (var t in Targets(request))
        {
            var r = Fixer.Fix(t.DisplayPath, t.Bytes, t.Baseline, EditorConfig.Resolve(t.FullPath), request.Options, normalize);
            if (!r.Changed && r.Remaining.Count == 0)
            {
                continue;
            }

            if (write && r.Changed)
            {
                File.WriteAllBytes(t.FullPath, r.Output);
            }

            results.Add((t, r));
        }

        return results;
    }

    private static IEnumerable<ScanTarget> PlainTargets(ScanRequest request, List<Regex> excludes)
    {
        var roots = request.Paths.Count == 0 ? ["."] : request.Paths;
        foreach (var root in roots)
        {
            var full = Path.GetFullPath(root, request.WorkingDirectory);
            IEnumerable<string> files = File.Exists(full) ? [full]
                : Directory.Exists(full) ? Walk(full)
                : throw new FileNotFoundException(Messages.T($"Path not found: {root}", $"Yol bulunamadı: {root}"), root);
            foreach (var file in files)
            {
                var display = Path.GetRelativePath(request.WorkingDirectory, file).Replace('\\', '/');
                if (IsExcluded(display, excludes) || FileSnapshot.LooksBinaryByName(file) || new FileInfo(file).Length > request.MaxFileBytes)
                {
                    continue;
                }

                yield return new ScanTarget(display, file, File.ReadAllBytes(file), null);
            }
        }
    }

    private static IEnumerable<ScanTarget> DiffTargets(ScanRequest request, List<Regex> excludes)
    {
        var repo = GitRepo.Discover(request.WorkingDirectory)
            ?? throw new GitException(Messages.T("Not inside a git repository.", "Bir git deposunun içinde değilsiniz."));
        var hasHead = repo.HasCommit();
        IReadOnlyList<ChangedFile> changes;
        string? baseRev;
        if (request.Mode == DiffMode.Staged)
        {
            changes = repo.StagedChanges();
            baseRev = hasHead ? "HEAD" : null;
        }
        else
        {
            baseRev = repo.ResolveBase(request.BaseRef ?? "HEAD");
            changes = repo.ChangesSince(baseRev, request.IncludeUntracked);
        }

        var filters = request.Paths.Select(p => repo.RelativePath(Path.GetFullPath(p, request.WorkingDirectory)).TrimEnd('/')).ToList();
        foreach (var change in changes)
        {
            if (filters.Count > 0 && !filters.Any(f => f == "." || change.Path == f || change.Path.StartsWith(f + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            if (IsExcluded(change.Path, excludes) || FileSnapshot.LooksBinaryByName(change.Path))
            {
                continue;
            }

            var full = repo.FullPath(change.Path);
            byte[]? current;
            byte[]? baseline = null;
            if (request.Mode == DiffMode.Staged)
            {
                // Compare git's stored forms with each other: index blob vs HEAD blob.
                current = repo.Show("", change.Path, asCheckedOut: false);
                if (baseRev is not null && change.BasePath is not null)
                {
                    baseline = repo.Show(baseRev, change.BasePath, asCheckedOut: false);
                }
            }
            else
            {
                current = File.Exists(full) ? File.ReadAllBytes(full) : null;
                if (baseRev is not null && change.BasePath is not null)
                {
                    baseline = repo.Show(baseRev, change.BasePath, asCheckedOut: true);
                }
            }

            if (current is null || current.Length > request.MaxFileBytes)
            {
                continue;
            }

            yield return new ScanTarget(change.Path, full, current, baseline);
        }
    }

    public static IEnumerable<string> Walk(string directory)
    {
        var stack = new Stack<string>();
        stack.Push(directory);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> files, dirs;
            try
            {
                files = Directory.EnumerateFiles(dir).OrderBy(f => f, StringComparer.Ordinal).ToList();
                dirs = Directory.EnumerateDirectories(dir).OrderByDescending(d => d, StringComparer.Ordinal).ToList();
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var f in files)
            {
                yield return f;
            }

            foreach (var d in dirs)
            {
                var info = new DirectoryInfo(d);
                if (!SkippedDirectories.Contains(info.Name) && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    stack.Push(d);
                }
            }
        }
    }

    private static bool IsExcluded(string relativePath, List<Regex> excludes) =>
        excludes.Any(r => r.IsMatch(relativePath) || r.IsMatch(relativePath.TrimStart('.', '/')));
}

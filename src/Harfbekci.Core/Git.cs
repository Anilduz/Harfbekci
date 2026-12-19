using System.Diagnostics;
using System.Text;

namespace Harfbekci;

public sealed class GitException(string message) : Exception(message);

/// <summary>A changed file: its path now and its path in the baseline (differs after a rename).</summary>
public sealed record ChangedFile(string Path, string? BasePath);

/// <summary>Thin wrapper over the git command line. Paths are repository-relative with forward slashes.</summary>
public sealed class GitRepo
{
    public string Root { get; }

    private GitRepo(string root) => Root = root;

    public static GitRepo? Discover(string startDirectory)
    {
        if (!Directory.Exists(startDirectory))
        {
            return null;
        }

        var (code, stdout, _) = Run(startDirectory, "rev-parse", "--show-toplevel");
        return code == 0 ? new GitRepo(Path.GetFullPath(Encoding.UTF8.GetString(stdout).Trim())) : null;
    }

    public bool HasCommit(string rev = "HEAD") => Run(Root, "rev-parse", "--verify", "--quiet", rev + "^{commit}").Code == 0;

    public string RelativePath(string fullPath) =>
        System.IO.Path.GetRelativePath(Root, System.IO.Path.GetFullPath(fullPath)).Replace('\\', '/');

    public string FullPath(string relativePath) => System.IO.Path.Combine(Root, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>
    /// Contents of <paramref name="path"/> at <paramref name="rev"/> ("" = the index). With
    /// <paramref name="asCheckedOut"/> the blob goes through git's eol/filter conversion so it can be compared
    /// byte-for-byte with the working tree (matters with core.autocrlf on Windows).
    /// </summary>
    public byte[]? Show(string rev, string path, bool asCheckedOut)
    {
        var spec = $"{rev}:{path}";
        var result = asCheckedOut ? Run(Root, "cat-file", "--filters", spec) : Run(Root, "cat-file", "blob", spec);
        return result.Code == 0 ? result.Stdout : null;
    }

    public IReadOnlyList<ChangedFile> StagedChanges() =>
        ParseNameStatus(Require(HasCommit()
            ? Run(Root, "diff", "--cached", "--name-status", "-z", "-M", "--diff-filter=ACMR")
            : Run(Root, "diff", "--cached", "--name-status", "-z", "--diff-filter=ACMR", EmptyTree)));

    /// <summary>Working-tree changes compared to <paramref name="baseRev"/>, plus untracked files when asked.</summary>
    public IReadOnlyList<ChangedFile> ChangesSince(string baseRev, bool includeUntracked)
    {
        var list = ParseNameStatus(Require(Run(Root, "diff", "--name-status", "-z", "-M", "--diff-filter=ACMR", baseRev))).ToList();
        if (includeUntracked)
        {
            var untracked = Require(Run(Root, "ls-files", "--others", "--exclude-standard", "-z"));
            foreach (var p in Encoding.UTF8.GetString(untracked).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                list.Add(new ChangedFile(p, null));
            }
        }

        return list;
    }

    /// <summary>The merge base of <paramref name="baseRev"/> and HEAD, so a PR is judged only on its own changes.</summary>
    public string ResolveBase(string baseRev)
    {
        if (!HasCommit(baseRev))
        {
            throw new GitException(Messages.T($"git revision '{baseRev}' not found (in CI, check out with fetch-depth: 0).",
                $"'{baseRev}' git sürümü bulunamadı (CI'da fetch-depth: 0 ile checkout yapın)."));
        }

        var mb = Run(Root, "merge-base", baseRev, "HEAD");
        return mb.Code == 0 ? Encoding.UTF8.GetString(mb.Stdout).Trim() : baseRev;
    }

    public bool ExistsAt(string rev, string path) => Run(Root, "cat-file", "-e", $"{rev}:{path}").Code == 0;

    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    private static byte[] Require((int Code, byte[] Stdout, string Stderr) r) =>
        r.Code == 0 ? r.Stdout : throw new GitException("git: " + r.Stderr.Trim());

    internal static IReadOnlyList<ChangedFile> ParseNameStatus(byte[] output)
    {
        var parts = Encoding.UTF8.GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<ChangedFile>();
        for (var i = 0; i < parts.Length; i++)
        {
            var status = parts[i];
            if (status.StartsWith('R') || status.StartsWith('C'))
            {
                var from = parts[++i];
                var to = parts[++i];
                result.Add(new ChangedFile(to, status.StartsWith('R') ? from : null));
            }
            else if (status.StartsWith('A'))
            {
                result.Add(new ChangedFile(parts[++i], null));
            }
            else
            {
                var p = parts[++i];
                result.Add(new ChangedFile(p, p));
            }
        }

        return result;
    }

    public static (int Code, byte[] Stdout, string Stderr) Run(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=off");
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            using var p = Process.Start(psi) ?? throw new GitException("could not start git");
            using var ms = new MemoryStream();
            var errTask = p.StandardError.ReadToEndAsync();
            p.StandardOutput.BaseStream.CopyTo(ms);
            p.WaitForExit();
            return (p.ExitCode, ms.ToArray(), errTask.Result);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new GitException(Messages.T("git was not found on PATH.", "PATH üzerinde git bulunamadı."));
        }
    }
}

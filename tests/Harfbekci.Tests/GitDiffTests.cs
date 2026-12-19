// harfbekci-disable: this file contains mojibake samples on purpose.
using System.Text;

namespace Harfbekci.Tests;

public class GitDiffTests
{
    private const string Legacy = "// Eski dosya: Ã¼ örneği bilerek bırakıldı\nclass A {}\n";

    [Fact]
    public void Staged_mode_reports_only_new_corruption()
    {
        using var repo = new TempRepo();
        repo.Write("A.cs", Legacy);
        repo.Commit();
        repo.Write("A.cs", Legacy + "// Yeni satÄ±r eklendi\n");
        repo.Git("add", "A.cs");

        var findings = Workspace.Check(new ScanRequest { Mode = DiffMode.Staged, WorkingDirectory = repo.Path });
        var f = Assert.Single(findings);
        Assert.Equal("A.cs", f.Path);
        Assert.Equal(3, f.Line);
    }

    [Fact]
    public void Staged_mode_checks_the_index_not_the_working_tree()
    {
        using var repo = new TempRepo();
        repo.Write("a.txt", "temiz\n");
        repo.Commit();
        repo.Write("a.txt", "bozuk: ÅŸ\n");
        repo.Git("add", "a.txt");
        repo.Write("a.txt", "düzeltildi ama eklenmedi\n");

        Assert.Single(Workspace.Check(new ScanRequest { Mode = DiffMode.Staged, WorkingDirectory = repo.Path }));
    }

    [Fact]
    public void Base_mode_compares_with_the_merge_base_and_sees_untracked_files()
    {
        using var repo = new TempRepo();
        repo.Write("README.md", "Merhaba dünya\n");
        repo.Commit();
        repo.Git("checkout", "-q", "-b", "feature");
        repo.Write("README.md", "Merhaba dÃ¼nya\n");
        repo.Commit("agent edit");
        repo.Write("notes/new.txt", "Ä°lk not\n");

        var findings = Workspace.Check(new ScanRequest { Mode = DiffMode.Base, BaseRef = "main", WorkingDirectory = repo.Path });
        Assert.Equal(new[] { "README.md", "notes/new.txt" }, findings.Select(f => f.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Base_mode_detects_crlf_churn_and_bom_removal()
    {
        using var repo = new TempRepo();
        repo.Write("w.txt", new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("satır 1\r\nsatır 2\r\n")).ToArray());
        repo.Commit();
        repo.Write("w.txt", "satır 1\nsatır 2\nsatır 3\n");

        var kinds = Workspace.Check(new ScanRequest { Mode = DiffMode.Base, BaseRef = "HEAD", WorkingDirectory = repo.Path }).Select(f => f.Kind).ToHashSet();
        Assert.Contains(FindingKind.BomRemoved, kinds);
        Assert.Contains(FindingKind.LineEndingChurn, kinds);
    }

    [Fact]
    public void Restore_puts_back_bom_line_endings_and_letters()
    {
        using var repo = new TempRepo();
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("Şirket\r\nÇalışan\r\n")).ToArray();
        repo.Write("t.txt", original);
        repo.Commit();
        repo.Write("t.txt", "Åžirket\nÃ‡alÄ±ÅŸan\nYeni Ã¼ye\n");

        var (code, output, _) = Cli.Run(repo.Path, "restore", "--write");
        Assert.Equal(0, code);
        Assert.Contains("t.txt", output);
        var expected = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("Şirket\r\nÇalışan\r\nYeni üye\r\n")).ToArray();
        Assert.Equal(expected, repo.Read("t.txt"));
    }

    [Fact]
    public void Renamed_files_use_the_old_path_as_baseline()
    {
        using var repo = new TempRepo();
        repo.Write("old.txt", "Ã¼ bilerek\nikinci\n");
        repo.Commit();
        repo.Git("mv", "old.txt", "new.txt");

        Assert.Empty(Workspace.Check(new ScanRequest { Mode = DiffMode.Staged, WorkingDirectory = repo.Path }));
    }

    [Fact]
    public void Staged_mode_works_before_the_first_commit()
    {
        using var repo = new TempRepo();
        repo.Write("ilk.txt", "Ã§ok gÃ¼zel\n");
        repo.Git("add", "ilk.txt");
        Assert.Equal(2, Workspace.Check(new ScanRequest { Mode = DiffMode.Staged, WorkingDirectory = repo.Path }).Count);
    }

    [Fact]
    public void Unknown_base_ref_gives_a_clear_error()
    {
        using var repo = new TempRepo();
        repo.Write("a.txt", "a\n");
        repo.Commit();
        var (code, _, err) = Cli.Run(repo.Path, "check", "--base", "origin/yok");
        Assert.Equal(2, code);
        Assert.Contains("fetch-depth", err);
    }

    [Fact]
    public void Diff_mode_outside_a_repository_fails_cleanly()
    {
        using var dir = new TempDir();
        var (code, _, err) = Cli.Run(dir.Path, "check", "--staged");
        Assert.Equal(2, code);
        Assert.Contains("git", err);
    }

    [Fact]
    public void Name_status_parser_handles_renames()
    {
        var raw = Encoding.UTF8.GetBytes("M\0a.cs\0R087\0eski.cs\0yeni.cs\0A\0b.cs\0");
        var parsed = GitRepo.ParseNameStatus(raw);
        Assert.Equal(new ChangedFile("a.cs", "a.cs"), parsed[0]);
        Assert.Equal(new ChangedFile("yeni.cs", "eski.cs"), parsed[1]);
        Assert.Equal(new ChangedFile("b.cs", null), parsed[2]);
    }
}

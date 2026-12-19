using System.Diagnostics;
using System.Text;

namespace Harfbekci.Tests;

internal static class Fixtures
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(Dir, name));

    public static string Text(string name) => Encoding.UTF8.GetString(Bytes(name));

    public static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    public static IReadOnlyList<Finding> Analyze(string name, byte[]? baseline = null, EditorConfigSettings? settings = null) =>
        Analyzer.Analyze(name, Bytes(name), baseline, settings ?? EditorConfigSettings.Empty);
}

/// <summary>A throwaway directory under the system temp folder.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "harfbekci-tests", Guid.NewGuid().ToString("N"));

    public TempDir()
    {
        Directory.CreateDirectory(Path);
        EditorConfig.ClearCache();
    }

    public string File(string relative) => System.IO.Path.Combine(Path, relative);

    public string Write(string relative, byte[] bytes)
    {
        var full = File(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, bytes);
        return full;
    }

    public string Write(string relative, string text) => Write(relative, Encoding.UTF8.GetBytes(text));

    public byte[] Read(string relative) => System.IO.File.ReadAllBytes(File(relative));

    public void Dispose()
    {
        EditorConfig.ClearCache();
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A temp directory with a git repository, autocrlf off so bytes stay as written.</summary>
internal sealed class TempRepo : IDisposable
{
    private readonly TempDir _dir = new();

    public string Path => _dir.Path;

    public TempRepo()
    {
        Git("init", "-q", "-b", "main");
        Git("config", "user.name", "Test");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "core.autocrlf", "false");
        Git("config", "commit.gpgsign", "false");
    }

    public string Write(string relative, byte[] bytes) => _dir.Write(relative, bytes);

    public string Write(string relative, string text) => _dir.Write(relative, text);

    public byte[] Read(string relative) => _dir.Read(relative);

    public string FullPath(string relative) => _dir.File(relative);

    public void Commit(string message = "commit")
    {
        Git("add", "-A");
        Git("commit", "-q", "-m", message);
    }

    public string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = Path, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err}");
        }

        return output;
    }

    public void Dispose() => _dir.Dispose();
}

internal static class Cli
{
    public static (int Code, string Out, string Err) RunWithStdin(string cwd, string stdin, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Harfbekci.Cli.CliApp.Run(args, new StringReader(stdin), o, e, cwd);
        return (code, o.ToString(), e.ToString());
    }

    public static (int Code, string Out, string Err) Run(string cwd, params string[] args) => RunWithStdin(cwd, "", args);
}

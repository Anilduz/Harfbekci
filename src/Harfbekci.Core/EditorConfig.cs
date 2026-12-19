using System.Text;
using System.Text.RegularExpressions;

namespace Harfbekci;

/// <summary>The two .editorconfig properties Harfbekci cares about.</summary>
public sealed record EditorConfigSettings(string? Charset, string? EndOfLine)
{
    public static readonly EditorConfigSettings Empty = new(null, null);

    /// <summary>true = must have BOM, false = must not, null = unspecified.</summary>
    public bool? ExpectsBom => Charset switch
    {
        "utf-8-bom" => true,
        "utf-8" => false,
        _ => null,
    };

    /// <summary>Charsets we can't reason about (latin1, utf-16*). Such files are skipped.</summary>
    public bool IsNonUtf8Charset => Charset is not null and not "utf-8" and not "utf-8-bom";

    public LineEnding? ExpectedLineEnding => EndOfLine switch
    {
        "lf" => LineEnding.Lf,
        "crlf" => LineEnding.CrLf,
        "cr" => LineEnding.Cr,
        _ => null,
    };
}

/// <summary>Minimal .editorconfig resolver: walks up from the file, honours root=true, supports *, **, ?, [..], {a,b} and {n..m}.</summary>
public static class EditorConfig
{
    internal sealed record Section(Regex Pattern, Dictionary<string, string> Props);

    internal sealed record ConfigFile(bool Root, List<Section> Sections);

    private static readonly Dictionary<string, ConfigFile?> Cache = new(StringComparer.Ordinal);
    private static readonly Lock CacheLock = new();

    public static void ClearCache()
    {
        lock (CacheLock)
        {
            Cache.Clear();
        }
    }

    public static EditorConfigSettings Resolve(string filePath)
    {
        var full = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(full);
        var chain = new List<(string Dir, ConfigFile Config)>();
        while (dir is not null)
        {
            var cfg = Load(Path.Combine(dir, ".editorconfig"));
            if (cfg is not null)
            {
                chain.Add((dir, cfg));
                if (cfg.Root)
                {
                    break;
                }
            }

            dir = Path.GetDirectoryName(dir);
        }

        string? charset = null, eol = null;
        // Closer files win, so apply from the outermost inwards.
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var (cfgDir, cfg) = chain[i];
            var relative = Path.GetRelativePath(cfgDir, full).Replace('\\', '/');
            foreach (var section in cfg.Sections)
            {
                if (!section.Pattern.IsMatch(relative))
                {
                    continue;
                }

                if (section.Props.TryGetValue("charset", out var c)) charset = c == "unset" ? null : c;
                if (section.Props.TryGetValue("end_of_line", out var e)) eol = e == "unset" ? null : e;
            }
        }

        return new EditorConfigSettings(charset, eol);
    }

    private static ConfigFile? Load(string path)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(path, out var cached))
            {
                return cached;
            }
        }

        ConfigFile? parsed = File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        lock (CacheLock)
        {
            Cache[path] = parsed;
        }

        return parsed;
    }

    internal static ConfigFile Parse(string content)
    {
        var root = false;
        var sections = new List<Section>();
        Section? current = null;
        foreach (var raw in FileSnapshot.SplitLines(content))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                current = new Section(GlobToRegex(line[1..^1]), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                sections.Add(current);
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim().ToLowerInvariant();
            var value = line[(eq + 1)..].Trim().ToLowerInvariant();
            if (current is null)
            {
                if (key == "root" && value == "true") root = true;
            }
            else
            {
                current.Props[key] = value;
            }
        }

        return new ConfigFile(root, sections);
    }

    internal static Regex GlobToRegex(string glob)
    {
        // A glob without '/' matches the file name in any directory.
        var anchored = glob.Contains('/');
        if (glob.StartsWith('/'))
        {
            glob = glob[1..];
        }

        var sb = new StringBuilder(anchored ? "^" : "^(?:.*/)?");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            switch (c)
            {
                case '*':
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        sb.Append(".*");
                        i++;
                    }
                    else
                    {
                        sb.Append("[^/]*");
                    }

                    break;
                case '?':
                    sb.Append("[^/]");
                    break;
                case '[':
                    var close = glob.IndexOf(']', i + 1);
                    if (close < 0)
                    {
                        sb.Append("\\[");
                        break;
                    }

                    var cls = glob[(i + 1)..close];
                    if (cls.StartsWith('!')) cls = "^" + cls[1..];
                    sb.Append('[').Append(cls.Replace("\\", "\\\\")).Append(']');
                    i = close;
                    break;
                case '{':
                    var end = glob.IndexOf('}', i + 1);
                    if (end < 0)
                    {
                        sb.Append("\\{");
                        break;
                    }

                    var inner = glob[(i + 1)..end];
                    var range = Regex.Match(inner, @"^(-?\d+)\.\.(-?\d+)$");
                    if (range.Success)
                    {
                        var a = int.Parse(range.Groups[1].Value);
                        var b = int.Parse(range.Groups[2].Value);
                        var nums = Enumerable.Range(Math.Min(a, b), Math.Abs(b - a) + 1).Select(n => n.ToString());
                        sb.Append("(?:").Append(string.Join('|', nums)).Append(')');
                    }
                    else
                    {
                        var parts = inner.Split(',').Select(p => GlobToRegex(p).ToString()[(p.Contains('/') ? 1 : 9)..^1]);
                        sb.Append("(?:").Append(string.Join('|', parts)).Append(')');
                    }

                    i = end;
                    break;
                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.CultureInvariant);
    }
}

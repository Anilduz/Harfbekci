using System.Text;

namespace Harfbekci;

public sealed record FixResult(byte[] Output, bool Changed, IReadOnlyList<string> Actions, IReadOnlyList<Finding> Remaining);

/// <summary>
/// Repairs a file. Mojibake is reversed only where the round trip is exact, BOM and line endings go back to
/// what .editorconfig asks for or, failing that, to the baseline (previous version) of the file.
/// Lines that already existed in the baseline are left alone.
/// </summary>
public static class Fixer
{
    public static FixResult Fix(
        string path,
        byte[] bytes,
        byte[]? baseline = null,
        EditorConfigSettings? settings = null,
        AnalyzerOptions? options = null,
        bool normalize = true)
    {
        settings ??= EditorConfigSettings.Empty;
        options ??= AnalyzerOptions.Default;
        var actions = new List<string>();
        var snap = FileSnapshot.FromBytes(bytes);
        if (snap.IsBinary || settings.IsNonUtf8Charset)
        {
            return new FixResult(bytes, false, actions, []);
        }

        var baseSnap = baseline is null ? null : FileSnapshot.FromBytes(baseline);
        if (baseSnap is { IsBinary: true })
        {
            baseSnap = null;
        }

        var text = snap.Text;
        if (!snap.IsValidUtf8 && baseSnap is not { IsValidUtf8: false })
        {
            var legacy = Analyzer.TryDecodeLegacy(snap, options.LegacyCodePage);
            if (legacy is not null)
            {
                text = legacy;
                actions.Add(Messages.T(
                    $"converted from {EncodingSupport.Strict(options.LegacyCodePage).WebName} to UTF-8",
                    $"{EncodingSupport.Strict(options.LegacyCodePage).WebName} kodlamasından UTF-8'e çevrildi"));
            }
            else
            {
                // We would only make things worse.
                return new FixResult(bytes, false, actions, Analyzer.Analyze(path, bytes, baseline, settings, options));
            }
        }

        var known = baseSnap is null ? null : new HashSet<string>(FileSnapshot.SplitLines(baseSnap.Text), StringComparer.Ordinal);
        var lines = SplitWithTerminators(text);
        int mojibakeFixed = 0, normalized = 0;
        var disabled = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var (content, term) = lines[i];
            if (content.Contains(Analyzer.DisableMarker, StringComparison.Ordinal)) { disabled = true; continue; }
            if (content.Contains(Analyzer.EnableMarker, StringComparison.Ordinal)) { disabled = false; continue; }
            if (disabled || content.Contains(Analyzer.IgnoreLineMarker, StringComparison.Ordinal) || known?.Contains(content) == true)
            {
                continue;
            }

            var (repaired, count, _) = MojibakeScanner.Repair(content, options.MinConfidence);
            mojibakeFixed += count;
            if (normalize && !repaired.IsNormalized(NormalizationForm.FormC))
            {
                repaired = repaired.Normalize(NormalizationForm.FormC);
                normalized++;
            }

            lines[i] = (repaired, term);
        }

        if (mojibakeFixed > 0)
        {
            actions.Add(Messages.T($"repaired {mojibakeFixed} mojibake sequence(s)", $"{mojibakeFixed} bozuk karakter dizisi onarıldı"));
        }

        if (normalized > 0)
        {
            actions.Add(Messages.T($"NFC-normalized {normalized} line(s)", $"{normalized} satır NFC'ye normalize edildi"));
        }

        var targetEol = options.CheckLineEndings ? TargetLineEnding(snap.LineEndings, baseSnap?.LineEndings, settings) : null;
        var sb = new StringBuilder(text.Length);
        var eolChanged = 0;
        foreach (var (content, term) in lines)
        {
            sb.Append(content);
            if (term.Length > 0 && targetEol is { } eol)
            {
                var wanted = FileSnapshot.Terminator(eol);
                if (wanted != term) eolChanged++;
                sb.Append(wanted);
            }
            else
            {
                sb.Append(term);
            }
        }

        if (eolChanged > 0)
        {
            actions.Add(Messages.T(
                $"rewrote {eolChanged} line ending(s) to {FileSnapshot.Describe(targetEol!.Value)}",
                $"{eolChanged} satır sonu {FileSnapshot.Describe(targetEol!.Value)} yapıldı"));
        }

        var wantBom = settings.ExpectsBom ?? baseSnap?.HasUtf8Bom ?? snap.HasUtf8Bom;
        if (wantBom != snap.HasUtf8Bom)
        {
            actions.Add(wantBom
                ? Messages.T("restored UTF-8 BOM", "UTF-8 BOM geri eklendi")
                : Messages.T("removed UTF-8 BOM", "UTF-8 BOM kaldırıldı"));
        }

        var body = EncodingSupport.Utf8NoBom.GetBytes(sb.ToString());
        var output = wantBom ? [0xEF, 0xBB, 0xBF, .. body] : body;
        var changed = !output.AsSpan().SequenceEqual(bytes);
        var remaining = Analyzer.Analyze(path, output, baseline, settings, options);
        return new FixResult(changed ? output : bytes, changed, actions, remaining);
    }

    private static LineEnding? TargetLineEnding(LineEndingStats now, LineEndingStats? before, EditorConfigSettings settings)
    {
        if (now.Kind == LineEnding.None)
        {
            return null;
        }

        if (settings.ExpectedLineEnding is { } expected)
        {
            return expected;
        }

        if (before is not null && before.Kind is LineEnding.Lf or LineEnding.CrLf or LineEnding.Cr)
        {
            return before.Kind;
        }

        return now.Kind == LineEnding.Mixed && before is null ? now.Dominant : null;
    }

    internal static List<(string Content, string Terminator)> SplitWithTerminators(string text)
    {
        var lines = new List<(string, string)>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '\r' or '\n')
            {
                var termLen = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                lines.Add((text[start..i], text.Substring(i, termLen)));
                i += termLen - 1;
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add((text[start..], string.Empty));
        }

        return lines;
    }
}

using System.Globalization;
using System.Text;

namespace Harfbekci;

public sealed record AnalyzerOptions
{
    public double MinConfidence { get; init; } = 0.5;

    /// <summary>Code page tried when a file is not valid UTF-8 (default Windows-1254).</summary>
    public int LegacyCodePage { get; init; } = 1254;

    public bool CheckNormalization { get; init; } = true;

    /// <summary>Set to false on Windows working trees where core.autocrlf rewrites line endings anyway.</summary>
    public bool CheckLineEndings { get; init; } = true;

    public static readonly AnalyzerOptions Default = new();
}

/// <summary>
/// Inspects a file's bytes. With a baseline (the previous version of the file) only corruption that the
/// baseline did not already have is reported; that is how agent edits are judged.
/// </summary>
public static class Analyzer
{
    public const string DisableMarker = "harfbekci-disable";
    public const string EnableMarker = "harfbekci-enable";
    public const string IgnoreLineMarker = "harfbekci-ignore";

    public static IReadOnlyList<Finding> Analyze(
        string path,
        byte[] bytes,
        byte[]? baseline = null,
        EditorConfigSettings? settings = null,
        AnalyzerOptions? options = null)
    {
        settings ??= EditorConfigSettings.Empty;
        options ??= AnalyzerOptions.Default;
        var findings = new List<Finding>();
        if (settings.IsNonUtf8Charset)
        {
            return findings;
        }

        var snap = FileSnapshot.FromBytes(bytes);
        if (snap.IsBinary)
        {
            return findings;
        }

        var baseSnap = baseline is null ? null : FileSnapshot.FromBytes(baseline);
        if (baseSnap is { IsBinary: true })
        {
            baseSnap = null;
        }

        CheckUtf8Validity(path, snap, baseSnap, options, findings);
        CheckLines(path, snap, baseSnap, options, findings);
        CheckBom(path, snap, baseSnap, settings, findings);
        if (options.CheckLineEndings)
        {
            CheckLineEndings(path, snap, baseSnap, settings, findings);
        }

        return findings.Where(f => f.Confidence >= options.MinConfidence).ToList();
    }

    private static void CheckUtf8Validity(string path, FileSnapshot snap, FileSnapshot? baseSnap, AnalyzerOptions options, List<Finding> findings)
    {
        if (snap.IsValidUtf8 || baseSnap is { IsValidUtf8: false })
        {
            return;
        }

        var (line, col) = FileSnapshot.LocateByte(snap.Bytes, snap.InvalidUtf8Offset);
        var legacy = TryDecodeLegacy(snap, options.LegacyCodePage);
        var enc = EncodingSupport.Strict(options.LegacyCodePage);
        var message = legacy is not null
            ? Messages.T(
                $"File is not valid UTF-8 (byte 0x{snap.Bytes[snap.InvalidUtf8Offset]:X2}); it looks like it was saved as {enc.WebName}. 'harfbekci fix --write' converts it back to UTF-8.",
                $"Dosya geçerli UTF-8 değil (0x{snap.Bytes[snap.InvalidUtf8Offset]:X2} baytı); {enc.WebName} olarak kaydedilmiş görünüyor. 'harfbekci fix --write' UTF-8'e geri çevirir.")
            : Messages.T(
                $"File is not valid UTF-8 (byte 0x{snap.Bytes[snap.InvalidUtf8Offset]:X2}).",
                $"Dosya geçerli UTF-8 değil (0x{snap.Bytes[snap.InvalidUtf8Offset]:X2} baytı).");
        findings.Add(new Finding(path, line, col, FindingKind.InvalidUtf8, message, 0.95, Fixable: legacy is not null));
    }

    internal static string? TryDecodeLegacy(FileSnapshot snap, int codePage)
    {
        try
        {
            var body = snap.Bytes.AsSpan(snap.HasUtf8Bom ? 3 : 0);
            var text = EncodingSupport.Strict(codePage).GetString(body);
            // Windows code pages map undefined bytes to C1 controls; real text never contains those.
            return text.Any(c => c is >= '\u0080' and <= '\u009F' || c < 0x20 && c is not ('\t' or '\r' or '\n' or '\f')) ? null : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static void CheckLines(string path, FileSnapshot snap, FileSnapshot? baseSnap, AnalyzerOptions options, List<Finding> findings)
    {
        var lines = FileSnapshot.SplitLines(snap.Text);
        var known = baseSnap is null ? null : new HashSet<string>(FileSnapshot.SplitLines(baseSnap.Text), StringComparer.Ordinal);
        var disabled = false;
        for (var n = 0; n < lines.Count; n++)
        {
            var line = lines[n];
            if (line.Contains(DisableMarker, StringComparison.Ordinal))
            {
                disabled = true;
                continue;
            }

            if (line.Contains(EnableMarker, StringComparison.Ordinal))
            {
                disabled = false;
                continue;
            }

            if (disabled || line.Contains(IgnoreLineMarker, StringComparison.Ordinal) || known?.Contains(line) == true)
            {
                continue;
            }

            var lineNo = n + 1;
            FindMojibake(path, lineNo, line, findings);

            if (snap.IsValidUtf8)
            {
                for (var i = line.IndexOf('\uFFFD'); i >= 0; i = line.IndexOf('\uFFFD', i + 1))
                {
                    findings.Add(new Finding(path, lineNo, i + 1, FindingKind.ReplacementCharacter,
                        Messages.T(
                            "U+FFFD replacement character: the original letter was lost when the file was decoded. Restore it by hand or from git.",
                            "U+FFFD yedek karakteri: dosya çözülürken asıl harf kaybolmuş. Elle ya da git geçmişinden düzeltin."),
                        1.0, "\uFFFD", Fixable: false));
                }
            }

            if (options.CheckNormalization && !line.IsNormalized(NormalizationForm.FormC))
            {
                var at = FirstNonNfcIndex(line);
                var cluster = StringInfo.GetNextTextElement(line, Math.Max(0, at));
                findings.Add(new Finding(path, lineNo, at + 1, FindingKind.NotNfc,
                    Messages.T(
                        $"Decomposed (NFD) text: \"{cluster}\" is {cluster.Length} code points, NFC form is \"{cluster.Normalize(NormalizationForm.FormC)}\". Search, sort and comparisons will miss it.",
                        $"Ayrıştırılmış (NFD) metin: \"{cluster}\" {cluster.Length} kod noktası, NFC hali \"{cluster.Normalize(NormalizationForm.FormC)}\". Arama, sıralama ve karşılaştırmalar bunu kaçırır."),
                    0.8, cluster, cluster.Normalize(NormalizationForm.FormC)));
            }
        }
    }

    private static void FindMojibake(string path, int lineNo, string line, List<Finding> findings)
    {
        var matches = MojibakeScanner.Scan(line);
        var i = 0;
        while (i < matches.Count)
        {
            // Merge adjacent matches into one run: "ÃƒÂ¼" or "Ä±Ã§". harfbekci-ignore
            var start = matches[i].Index;
            var end = matches[i].Index + matches[i].Length;
            var confidence = matches[i].Confidence;
            var entry = matches[i].Entry;
            var j = i + 1;
            while (j < matches.Count && matches[j].Index == end)
            {
                end += matches[j].Length;
                confidence = Math.Max(confidence, matches[j].Confidence);
                j++;
            }

            var found = line[start..end];
            var (repaired, _, passes) = MojibakeScanner.Repair(found, minConfidence: 0);
            var kind = passes >= 2 ? FindingKind.DoubleEncoding : FindingKind.Mojibake;
            if (kind == FindingKind.DoubleEncoding)
            {
                confidence = Math.Max(confidence, 0.95);
            }

            var message = kind == FindingKind.DoubleEncoding
                ? Messages.T(
                    $"Double-encoded text \"{found}\" should be \"{repaired}\" (UTF-8 read as {entry.CodePageName}, twice).",
                    $"İki kez kodlanmış metin: \"{found}\" aslında \"{repaired}\" (UTF-8, iki kez {entry.CodePageName} olarak okunmuş).")
                : Messages.T(
                    $"Mojibake \"{found}\" should be \"{repaired}\" (UTF-8 read as {entry.CodePageName}).",
                    $"Bozuk karakter: \"{found}\" aslında \"{repaired}\" (UTF-8, {entry.CodePageName} olarak okunmuş).");
            findings.Add(new Finding(path, lineNo, start + 1, kind, message, Math.Round(confidence, 2), found, repaired));
            i = j;
        }
    }

    private static int FirstNonNfcIndex(string line)
    {
        for (var i = 0; i < line.Length; i++)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(line[i]);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                // Point at the base character the mark belongs to.
                var probe = line.Substring(Math.Max(0, i - 1), Math.Min(2, line.Length - Math.Max(0, i - 1)));
                if (!probe.IsNormalized(NormalizationForm.FormC))
                {
                    return Math.Max(0, i - 1);
                }
            }
        }

        // Singletons such as U+212B ANGSTROM SIGN.
        for (var i = 0; i < line.Length; i++)
        {
            if (!line[i].ToString().IsNormalized(NormalizationForm.FormC))
            {
                return i;
            }
        }

        return 0;
    }

    private static void CheckBom(string path, FileSnapshot snap, FileSnapshot? baseSnap, EditorConfigSettings settings, List<Finding> findings)
    {
        var hasBom = snap.HasUtf8Bom;
        if (settings.ExpectsBom == hasBom)
        {
            return;
        }

        if (baseSnap is not null)
        {
            if (baseSnap.HasUtf8Bom == hasBom)
            {
                return;
            }

            findings.Add(hasBom
                ? new Finding(path, 1, 1, FindingKind.BomAdded,
                    Messages.T("A UTF-8 BOM (EF BB BF) was added to a file that had none. Many tools (bash shebangs, JSON parsers, PHP) break on it.",
                        "BOM'suz bir dosyaya UTF-8 BOM (EF BB BF) eklenmiş. Bash shebang, JSON ayrıştırıcılar ve PHP gibi araçlar bundan bozulur."),
                    0.9)
                : new Finding(path, 1, 1, FindingKind.BomRemoved,
                    Messages.T("The file's UTF-8 BOM was removed. Some Windows tools (older Visual Studio, Excel CSV, PowerShell 5) rely on it.",
                        "Dosyanın UTF-8 BOM'u silinmiş. Bazı Windows araçları (eski Visual Studio, Excel CSV, PowerShell 5) buna güvenir."),
                    0.9));
            return;
        }

        if (settings.ExpectsBom is { } expected)
        {
            findings.Add(new Finding(path, 1, 1, FindingKind.BomMismatch,
                expected
                    ? Messages.T(".editorconfig says charset = utf-8-bom but the file has no BOM.", ".editorconfig charset = utf-8-bom diyor ama dosyada BOM yok.")
                    : Messages.T(".editorconfig says charset = utf-8 but the file starts with a BOM.", ".editorconfig charset = utf-8 diyor ama dosya BOM ile başlıyor."),
                0.9));
        }
    }

    private static void CheckLineEndings(string path, FileSnapshot snap, FileSnapshot? baseSnap, EditorConfigSettings settings, List<Finding> findings)
    {
        var now = snap.LineEndings;
        var expected = settings.ExpectedLineEnding;
        if (now.Kind == LineEnding.None)
        {
            return;
        }

        if (baseSnap is not null)
        {
            var before = baseSnap.LineEndings;
            if (before.Kind == now.Kind || before.Kind is LineEnding.None or LineEnding.Mixed)
            {
                return;
            }

            if (now.Kind == LineEnding.Mixed)
            {
                var line = FirstDeviatingLine(snap.Text, before.Kind);
                findings.Add(new Finding(path, line, 1, FindingKind.MixedLineEndings,
                    Messages.T(
                        $"The file used {FileSnapshot.Describe(before.Kind)} everywhere, now it mixes CRLF ({now.CrLf}) and LF ({now.Lf}). First different line: {line}.",
                        $"Dosya her yerde {FileSnapshot.Describe(before.Kind)} kullanıyordu, şimdi CRLF ({now.CrLf}) ve LF ({now.Lf}) karışık. İlk farklı satır: {line}."),
                    0.9));
                return;
            }

            if (expected == now.Kind)
            {
                return;
            }

            findings.Add(new Finding(path, 1, 1, FindingKind.LineEndingChurn,
                Messages.T(
                    $"Every line ending changed from {FileSnapshot.Describe(before.Kind)} to {FileSnapshot.Describe(now.Kind)}; the diff will show the whole file as rewritten.",
                    $"Tüm satır sonları {FileSnapshot.Describe(before.Kind)} → {FileSnapshot.Describe(now.Kind)} değişmiş; diff tüm dosyayı değişmiş gösterecek."),
                0.9));
            return;
        }

        if (now.Kind == LineEnding.Mixed)
        {
            var target = expected ?? now.Dominant;
            var line = FirstDeviatingLine(snap.Text, target);
            findings.Add(new Finding(path, line, 1, FindingKind.MixedLineEndings,
                Messages.T(
                    $"Mixed line endings: CRLF {now.CrLf}, LF {now.Lf}, CR {now.Cr}. First line not using {FileSnapshot.Describe(target)}: {line}.",
                    $"Karışık satır sonları: CRLF {now.CrLf}, LF {now.Lf}, CR {now.Cr}. {FileSnapshot.Describe(target)} kullanmayan ilk satır: {line}."),
                0.85));
            return;
        }

        if (expected is { } exp && now.Kind != exp)
        {
            findings.Add(new Finding(path, 1, 1, FindingKind.LineEndingMismatch,
                Messages.T(
                    $".editorconfig says end_of_line = {FileSnapshot.Describe(exp).ToLowerInvariant()} but the file uses {FileSnapshot.Describe(now.Kind)}.",
                    $".editorconfig end_of_line = {FileSnapshot.Describe(exp).ToLowerInvariant()} diyor ama dosya {FileSnapshot.Describe(now.Kind)} kullanıyor."),
                0.8));
        }
    }

    internal static int FirstDeviatingLine(string text, LineEnding expected)
    {
        var line = 1;
        for (var i = 0; i < text.Length; i++)
        {
            LineEnding found;
            if (text[i] == '\r')
            {
                found = i + 1 < text.Length && text[i + 1] == '\n' ? LineEnding.CrLf : LineEnding.Cr;
                if (found == LineEnding.CrLf) i++;
            }
            else if (text[i] == '\n')
            {
                found = LineEnding.Lf;
            }
            else
            {
                continue;
            }

            if (found != expected)
            {
                return line;
            }

            line++;
        }

        return 1;
    }
}

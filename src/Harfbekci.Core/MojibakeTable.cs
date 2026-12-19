using System.Collections.Frozen;
using System.Text;

namespace Harfbekci;

/// <summary>One known corrupted sequence: what UTF-8 bytes of <see cref="Original"/> look like when read with <see cref="CodePage"/>.</summary>
public sealed record MojibakeEntry(string Corrupted, string Original, int CodePage, string CodePageName, bool IsOem);

/// <summary>
/// Table of mojibake sequences, generated at startup by round-tripping every candidate character:
/// UTF-8 bytes → decode with a legacy code page. Only exact, reversible mappings are kept.
/// </summary>
public static class MojibakeTable
{
    /// <summary>Code pages that UTF-8 commonly gets misread as. Order matters: earlier pages win on conflicts.</summary>
    public static readonly IReadOnlyList<(int CodePage, string Name, bool Oem)> CodePages =
    [
        (1252, "Windows-1252", false),
        (1254, "Windows-1254 (Turkish)", false),
        (28599, "ISO-8859-9 (Latin-5, Turkish)", false),
        (28591, "ISO-8859-1 (Latin-1)", false),
        (857, "OEM 857 (Turkish console)", true),
        (850, "OEM 850 (Western console)", true),
        (437, "OEM 437 (US console)", true),
    ];

    /// <summary>Turkish letters, the ones this tool cares about most.</summary>
    public const string TurkishLetters = "çğıöşüÇĞİÖŞÜâîûÂÎÛ";

    private static readonly Lazy<FrozenDictionary<string, MojibakeEntry>> Lookup = new(Build);

    static MojibakeTable() => EncodingSupport.EnsureRegistered();

    public static FrozenDictionary<string, MojibakeEntry> Entries => Lookup.Value;

    public static int MaxLength => 3;

    public static bool TryGet(string corrupted, out MojibakeEntry entry) =>
        Entries.TryGetValue(corrupted, out entry!);

    /// <summary>Characters whose UTF-8 form is checked against every code page.</summary>
    public static IEnumerable<char> SourceCharacters()
    {
        for (var c = '\u00A0'; c <= '\u017F'; c++)
        {
            yield return c;
        }

        foreach (var c in "\u0192\u02C6\u02DC\u2013\u2014\u2018\u2019\u201A\u201C\u201D\u201E\u2020\u2021\u2022\u2026\u2030\u2039\u203A\u20AC\u2122")
        {
            yield return c;
        }
    }

    private static FrozenDictionary<string, MojibakeEntry> Build()
    {
        var map = new Dictionary<string, MojibakeEntry>(StringComparer.Ordinal);
        foreach (var (cp, name, oem) in CodePages)
        {
            var enc = Encoding.GetEncoding(cp, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            foreach (var ch in SourceCharacters())
            {
                var original = ch.ToString();
                var bytes = Encoding.UTF8.GetBytes(original);
                string corrupted;
                try
                {
                    corrupted = enc.GetString(bytes);
                    // Round trip: the corrupted text must turn back into exactly the same bytes.
                    if (!enc.GetBytes(corrupted).AsSpan().SequenceEqual(bytes))
                    {
                        continue;
                    }
                }
                catch (DecoderFallbackException)
                {
                    continue;
                }
                catch (EncoderFallbackException)
                {
                    continue;
                }

                if (corrupted.Length < 2 || corrupted == original || corrupted.Any(c => c < 0x20))
                {
                    continue;
                }

                map.TryAdd(corrupted, new MojibakeEntry(corrupted, original, cp, name, oem));
            }
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

public static class EncodingSupport
{
    private static int _registered;

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }

    public static Encoding Strict(int codePage)
    {
        EnsureRegistered();
        return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    public static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Parses names like "1254", "windows-1254", "cp1254", "iso-8859-9", "latin5".</summary>
    public static Encoding? Parse(string name)
    {
        EnsureRegistered();
        var n = name.Trim().ToLowerInvariant();
        if (n.StartsWith("cp", StringComparison.Ordinal) && int.TryParse(n.AsSpan(2), out var cpNum))
        {
            return Strict(cpNum);
        }

        if (int.TryParse(n, out var num))
        {
            return Strict(num);
        }

        if (n is "latin5")
        {
            return Strict(28599);
        }

        try
        {
            return Encoding.GetEncoding(n, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

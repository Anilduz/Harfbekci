using System.Text;

namespace Harfbekci;

public readonly record struct MojibakeMatch(int Index, int Length, MojibakeEntry Entry, double Confidence);

/// <summary>Finds mojibake sequences in text and repairs them.</summary>
public static class MojibakeScanner
{
    // Second characters that can legitimately follow a real "Ã", "Â", "Ä" or "Å" at the end of a word,
    // e.g. Portuguese "IRMÃ”" or "MAMÃ…". In that position the sequence is ambiguous.
    private const string AmbiguousTrailing = "\u2026\u201A\u201E\u201C\u201D\u2018\u2019\u2013\u2014\u2022\u2039\u203A\u00AB\u00BB\u00A1\u00BF\u00B4\u00B7";

    public static IReadOnlyList<MojibakeMatch> Scan(string text) => Scan(text.AsSpan());

    public static IReadOnlyList<MojibakeMatch> Scan(ReadOnlySpan<char> text)
    {
        List<MojibakeMatch>? result = null;
        var entries = MojibakeTable.Entries;
        var lookup = entries.GetAlternateLookup<ReadOnlySpan<char>>();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] < 0x80)
            {
                i++;
                continue;
            }

            var matched = false;
            for (var len = Math.Min(MojibakeTable.MaxLength, text.Length - i); len >= 2; len--)
            {
                if (lookup.TryGetValue(text.Slice(i, len), out var entry))
                {
                    result ??= [];
                    result.Add(new MojibakeMatch(i, len, entry, Score(text, i, len, entry)));
                    i += len;
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                i++;
            }
        }

        return (IReadOnlyList<MojibakeMatch>?)result ?? [];
    }

    internal static double Score(ReadOnlySpan<char> text, int index, int length, MojibakeEntry entry)
    {
        var prev = index > 0 ? text[index - 1] : ' ';
        var next = index + length < text.Length ? text[index + length] : ' ';
        var original = entry.Original[0];

        if (!entry.IsOem && length == 2 && AmbiguousTrailing.Contains(entry.Corrupted[1]) && !char.IsLetterOrDigit(next))
        {
            // "IRMÃ”" (Portuguese) vs. "Ô" (mojibake for Ô): can't tell, stay quiet by default.
            return 0.3;
        }

        var score = entry.IsOem ? 0.5 : 0.75;
        if (char.IsLetter(prev) || char.IsLetter(next))
        {
            score += 0.15;
        }

        if (char.IsLetter(original))
        {
            score += 0.05;
        }

        if (MojibakeTable.TurkishLetters.Contains(original))
        {
            score += 0.05;
        }

        return Math.Min(score, 0.99);
    }

    /// <summary>Replaces mojibake matches at or above <paramref name="minConfidence"/>. Runs up to three passes to undo double encoding.</summary>
    public static (string Text, int Replacements, int Passes) Repair(string text, double minConfidence = 0.5)
    {
        var total = 0;
        var passes = 0;
        for (var pass = 0; pass < 3; pass++)
        {
            var matches = Scan(text).Where(m => m.Confidence >= minConfidence).ToList();
            if (matches.Count == 0)
            {
                break;
            }

            var sb = new StringBuilder(text.Length);
            var pos = 0;
            foreach (var m in matches)
            {
                sb.Append(text, pos, m.Index - pos).Append(m.Entry.Original);
                pos = m.Index + m.Length;
            }

            sb.Append(text, pos, text.Length - pos);
            var candidate = sb.ToString();

            // Validation: a repair may never introduce U+FFFD and must make the text shorter.
            if (candidate.Contains('\uFFFD') && !text.Contains('\uFFFD') || candidate.Length >= text.Length)
            {
                break;
            }

            text = candidate;
            total += matches.Count;
            passes++;
        }

        return (text, total, passes);
    }
}

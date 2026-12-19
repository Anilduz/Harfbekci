using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace Harfbekci;

public enum BomKind { None, Utf8, Utf16LE, Utf16BE, Utf32LE, Utf32BE }

public enum LineEnding { None, Lf, CrLf, Cr, Mixed }

public sealed record LineEndingStats(int Lf, int CrLf, int Cr)
{
    public int Total => Lf + CrLf + Cr;

    public LineEnding Kind
    {
        get
        {
            var kinds = (Lf > 0 ? 1 : 0) + (CrLf > 0 ? 1 : 0) + (Cr > 0 ? 1 : 0);
            if (kinds == 0) return LineEnding.None;
            if (kinds > 1) return LineEnding.Mixed;
            return Lf > 0 ? LineEnding.Lf : CrLf > 0 ? LineEnding.CrLf : LineEnding.Cr;
        }
    }

    /// <summary>The most common line ending, or None for a single-line file.</summary>
    public LineEnding Dominant =>
        Total == 0 ? LineEnding.None
        : CrLf >= Lf && CrLf >= Cr ? LineEnding.CrLf
        : Lf >= Cr ? LineEnding.Lf
        : LineEnding.Cr;
}

/// <summary>A file's bytes plus everything we know about its encoding.</summary>
public sealed class FileSnapshot
{
    private static readonly string[] BinaryExtensions =
    [
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".pdf", ".zip", ".gz", ".7z", ".rar", ".tar",
        ".dll", ".exe", ".so", ".dylib", ".pdb", ".nupkg", ".snk", ".woff", ".woff2", ".ttf", ".otf", ".eot",
        ".mp3", ".mp4", ".wav", ".ogg", ".avi", ".mov", ".class", ".jar", ".pyc", ".wasm", ".db", ".sqlite",
    ];

    public required byte[] Bytes { get; init; }
    public required BomKind Bom { get; init; }
    public required bool IsBinary { get; init; }
    public required bool IsValidUtf8 { get; init; }

    /// <summary>Byte offset of the first invalid UTF-8 sequence (after the BOM), or -1.</summary>
    public required int InvalidUtf8Offset { get; init; }

    /// <summary>Decoded text without BOM. Invalid UTF-8 bytes become U+FFFD here.</summary>
    public required string Text { get; init; }

    public required LineEndingStats LineEndings { get; init; }

    public bool HasUtf8Bom => Bom == BomKind.Utf8;

    public static bool LooksBinaryByName(string path) =>
        BinaryExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static FileSnapshot FromBytes(byte[] bytes)
    {
        var bom = DetectBom(bytes);
        if (bom is not (BomKind.None or BomKind.Utf8))
        {
            // UTF-16/32 files are out of scope; treat them as opaque.
            return new FileSnapshot
            {
                Bytes = bytes, Bom = bom, IsBinary = true, IsValidUtf8 = false, InvalidUtf8Offset = -1,
                Text = string.Empty, LineEndings = new LineEndingStats(0, 0, 0),
            };
        }

        var bomLength = bom == BomKind.Utf8 ? 3 : 0;
        var body = bytes.AsSpan(bomLength);
        var isBinary = LooksBinary(body);
        var invalid = FindInvalidUtf8(body);
        var text = isBinary ? string.Empty : EncodingSupport.Utf8NoBom.GetString(body);
        return new FileSnapshot
        {
            Bytes = bytes,
            Bom = bom,
            IsBinary = isBinary,
            IsValidUtf8 = invalid < 0,
            InvalidUtf8Offset = invalid < 0 ? -1 : invalid + bomLength,
            Text = text,
            LineEndings = CountLineEndings(text),
        };
    }

    public static BomKind DetectBom(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return BomKind.Utf8;
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00])) return BomKind.Utf32LE;
        if (b.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF])) return BomKind.Utf32BE;
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return BomKind.Utf16LE;
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return BomKind.Utf16BE;
        return BomKind.None;
    }

    /// <summary>A NUL byte in the first 8 KB means binary, the same heuristic git uses.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> body) => body[..Math.Min(body.Length, 8000)].Contains((byte)0);

    public static int FindInvalidUtf8(ReadOnlySpan<byte> body)
    {
        if (Utf8.IsValid(body))
        {
            return -1;
        }

        var buffer = ArrayPool<char>.Shared.Rent(Math.Max(16, body.Length));
        try
        {
            var status = Utf8.ToUtf16(body, buffer, out var read, out _, replaceInvalidSequences: false);
            return status == OperationStatus.Done ? -1 : read;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    public static LineEndingStats CountLineEndings(string text)
    {
        int lf = 0, crlf = 0, cr = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                {
                    cr++;
                }
            }
            else if (text[i] == '\n')
            {
                lf++;
            }
        }

        return new LineEndingStats(lf, crlf, cr);
    }

    /// <summary>Splits text into lines without their terminators.</summary>
    public static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '\r' or '\n')
            {
                lines.Add(text[start..i]);
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    /// <summary>1-based line and column of a byte offset in a byte array.</summary>
    public static (int Line, int Column) LocateByte(byte[] bytes, int offset)
    {
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < offset && i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        var col = Encoding.UTF8.GetCharCount(bytes, lineStart, Math.Max(0, offset - lineStart)) + 1;
        return (line, col);
    }

    public static string Describe(LineEnding e) => e switch
    {
        LineEnding.CrLf => "CRLF",
        LineEnding.Lf => "LF",
        LineEnding.Cr => "CR",
        LineEnding.Mixed => "mixed",
        _ => "none",
    };

    public static string Terminator(LineEnding e) => e switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Cr => "\r",
        _ => "\n",
    };
}

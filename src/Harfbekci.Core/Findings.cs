namespace Harfbekci;

/// <summary>Kinds of corruption Harfbekci reports. Each kind has a stable rule id (HB001...).</summary>
public enum FindingKind
{
    Mojibake,
    DoubleEncoding,
    ReplacementCharacter,
    InvalidUtf8,
    BomAdded,
    BomRemoved,
    BomMismatch,
    LineEndingChurn,
    MixedLineEndings,
    LineEndingMismatch,
    NotNfc,
}

/// <summary>A single problem in a file. Line and column are 1-based; column counts UTF-16 code units.</summary>
public sealed record Finding(
    string Path,
    int Line,
    int Column,
    FindingKind Kind,
    string Message,
    double Confidence,
    string? Found = null,
    string? Suggestion = null,
    bool Fixable = true)
{
    public string RuleId => Rules.Get(Kind).Id;
}

public sealed record RuleInfo(string Id, FindingKind Kind, string Name, string ShortEn, string ShortTr, string Level);

public static class Rules
{
    public static readonly IReadOnlyList<RuleInfo> All =
    [
        new("HB001", FindingKind.Mojibake, "mojibake", "UTF-8 text decoded with a legacy code page (mojibake)", "UTF-8 metin eski bir kod sayfasıyla okunmuş (mojibake)", "error"),
        new("HB002", FindingKind.DoubleEncoding, "double-encoding", "Text encoded to UTF-8 twice", "Metin iki kez UTF-8'e çevrilmiş", "error"),
        new("HB003", FindingKind.ReplacementCharacter, "replacement-character", "U+FFFD replacement character: the original letter is lost", "U+FFFD yedek karakteri: asıl harf kaybolmuş", "error"),
        new("HB004", FindingKind.InvalidUtf8, "invalid-utf8", "File is not valid UTF-8", "Dosya geçerli UTF-8 değil", "error"),
        new("HB005", FindingKind.BomAdded, "bom-added", "A byte order mark was added", "Dosyaya BOM eklenmiş", "warning"),
        new("HB006", FindingKind.BomRemoved, "bom-removed", "The byte order mark was removed", "Dosyadaki BOM silinmiş", "warning"),
        new("HB007", FindingKind.BomMismatch, "bom-mismatch", "BOM does not match .editorconfig charset", "BOM, .editorconfig charset ayarıyla uyuşmuyor", "warning"),
        new("HB008", FindingKind.LineEndingChurn, "line-ending-churn", "Line endings of the whole file were converted", "Dosyanın tüm satır sonları değiştirilmiş", "warning"),
        new("HB009", FindingKind.MixedLineEndings, "mixed-line-endings", "File mixes CRLF and LF line endings", "Dosyada CRLF ve LF karışık", "warning"),
        new("HB010", FindingKind.LineEndingMismatch, "line-ending-mismatch", "Line endings do not match .editorconfig end_of_line", "Satır sonları .editorconfig end_of_line ayarıyla uyuşmuyor", "warning"),
        new("HB011", FindingKind.NotNfc, "not-nfc", "Text is not NFC-normalized (decomposed letters)", "Metin NFC normalize değil (ayrıştırılmış harfler)", "warning"),
    ];

    public static RuleInfo Get(FindingKind kind) => All.First(r => r.Kind == kind);
}

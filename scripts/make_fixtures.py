#!/usr/bin/env python3
"""Regenerates tests/Harfbekci.Tests/fixtures.

The fixtures are produced independently of the .NET code (Python codecs), so the tests do not
just check the tool against its own table. All text is made up for the tests.
Run: python3 scripts/make_fixtures.py
"""
import codecs
import pathlib
import unicodedata

OUT = pathlib.Path(__file__).resolve().parent.parent / "tests" / "Harfbekci.Tests" / "fixtures"


def c1_fallback(err):
    # Windows maps undefined bytes (0x81, 0x8D, 0x8F, 0x90, 0x9D) to the matching C1 control.
    return "".join(chr(b) for b in err.object[err.start:err.end]), err.end


codecs.register_error("c1", c1_fallback)


def mojibake(text, codepage, layers=1):
    for _ in range(layers):
        text = text.encode("utf-8").decode(codepage, errors="c1")
    return text


TR = [
    "Şirketin yazılım ekibi güncellemeyi çarşamba günü yayınladı.",
    "İstanbul ofisindeki öğrenciler ılık çay içip şüpheli testleri inceledi.",
    "Kullanıcı ayarları değiştiğinde uygulama yeniden başlatılmalıdır.",
    "Ölçüm sonuçları: ağır, ılgın, üşümüş göçmen kuşlar, Çağrı ve Işıl.",
    "Hata mesajı: Geçersiz şifre girildi, lütfen tekrar deneyiniz.",
]


def write(name, data):
    path = OUT / name
    path.write_bytes(data if isinstance(data, bytes) else data.encode("utf-8"))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    clean = "\n".join(TR) + "\n"
    write("tr_clean.txt", clean)
    write("tr_cp1252_mojibake.txt", mojibake(clean, "cp1252"))
    write("tr_cp1254_mojibake.txt", mojibake(clean, "cp1254"))
    write("tr_iso8859_9_mojibake.txt", mojibake(clean, "iso8859_9"))
    write("tr_double_encoded.txt", mojibake(clean, "cp1252", layers=2))
    write("tr_oem857_console.txt", mojibake(clean, "cp857"))

    # An agent edited one string literal of an otherwise healthy C# file.
    cs_lines = [
        "namespace Ornek;",
        "",
        "public static class Mesajlar",
        "{",
        '    public const string Giris = "Hoş geldiniz, lütfen giriş yapın.";',
        '    public const string Hata = "' + mojibake("Şifre doğrulanamadı, tekrar deneyin.", "cp1252") + '";',
        '    public const string Cikis = "Güle güle, oturum kapatıldı.";',
        "}",
        "",
    ]
    write("tr_partial_mojibake.cs", "\n".join(cs_lines))

    write("tr_replacement_char.txt", clean.replace("ş", "\ufffd").replace("ı", "\ufffd", 2))
    write("tr_windows1254_saved.txt", clean.encode("cp1254"))
    write("tr_nfd.txt", unicodedata.normalize("NFD", clean))
    write("tr_bom_crlf.txt", b"\xef\xbb\xbf" + clean.replace("\n", "\r\n").encode("utf-8"))

    mixed = clean.replace("\n", "\r\n")
    lines = mixed.split("\r\n")
    mixed = "\r\n".join(lines[:2]) + "\r\n" + "\n".join(lines[2:])
    write("tr_mixed_eol.txt", mixed)

    write("en_smart_quotes_mojibake.md", mojibake(
        "# Release notes\n\nIt’s “ready” – finally… The price is 5 € per seat.\n", "cp1252"))

    # Legitimate text in languages that use Ã, Â, Ä, Å on their own. Must not be flagged.
    write("pt_legit.txt",
          "SÃO PAULO E MARANHÃO\nNÃO HÁ PÃO NA MÃE.\nA IRMÃ” disse ela, e a MAMÃ… calou.\n"
          "Ação, coração, informação e órgãos públicos.\n")
    write("fr_legit.txt",
          "À propos de l'été: Ça va? L'élève a mangé un gâteau à Noël.\n"
          "ÉCOLE, CÂBLE, CŒUR et HÔTEL — « Très bien ! »\n")
    write("de_legit.txt",
          "Ärger über Größe: Öl, Übermaß, Straße.\nÄRZTE IN ÖSTERREICH – „Grüße“ aus München.\n")
    write("nordic_legit.txt",
          "Århus og Ålborg ligger i Danmark. Även Åsa åt smörgås.\nÆBLE, ØL og ÅL.\n")
    write("es_legit.txt", "¿Dónde está el niño? ¡Mañana! AÑO, ÑANDÚ y CAÑÓN.\n")

    # Binary content with a text-looking extension.
    write("sample.dat", b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR" + "Ã¼Ä±".encode("utf-8") + b"\x00" * 32)  # harfbekci-ignore

    write("suppressed.md",
          "Bu satır normal.\n"
          "Örnek bozulma: " + mojibake("güzel", "cp1252") + " <!-- harfbekci-ignore -->\n"
          "<!-- harfbekci-disable -->\n"
          "| " + mojibake("ş", "cp1252") + " | ş |\n"
          "<!-- harfbekci-enable -->\n"
          "Son satır temiz.\n")


if __name__ == "__main__":
    main()

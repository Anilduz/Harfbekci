# Harfbekci

[![CI](https://github.com/Anilduz/harfbekci/actions/workflows/ci.yml/badge.svg)](https://github.com/Anilduz/harfbekci/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**Türkçe:** Yapay zekâ kodlama ajanlarının (Claude Code, Codex, Cursor, Copilot, Gemini CLI) dosyalarda bıraktığı bozuk Türkçe karakterleri, U+FFFD işaretlerini, BOM ve CRLF/LF değişikliklerini yakalayıp onaran .NET aracı.

**English:** A .NET tool that catches and repairs the mojibake, U+FFFD, BOM and CRLF/LF churn that AI coding agents leave in your files. [English section below](#english).

---

## Sorun

Ajan bir dosyayı düzenliyor, derleme geçiyor, diff'e bakınca şunu görüyorsunuz:

<!-- harfbekci-disable -->

| Olması gereken | Ajan düzenlemesinden sonra | Neden |
|---|---|---|
| `"Geçersiz şifre"` | `"GeÃ§ersiz ÅŸifre"` | UTF-8 baytları Windows-1252/1254 olarak okunup tekrar UTF-8 yazılmış |
| `İstanbul, ılık` | `Ä°stanbul, Ä±lÄ±k` | Aynı hata, Türkçeye özgü harflerde |
| `üzüm` | `ÃƒÂ¼zÃƒÂ¼m` | Aynı hata iki kez (double encoding) |
| `ılık üzüm` | `─▒l─▒k ├╝z├╝m` | Windows konsolu (OEM 857) çıktısı dosyaya yazılmış |
| `şifre` | `�ifre` | Harf geri dönüşü olmayan biçimde kaybolmuş (U+FFFD) |
| CRLF dosya | Yeni satırlar LF, ya da tüm dosya LF | Diff'te dosyanın tamamı değişmiş görünür |
| BOM'lu `.csproj` / BOM'suz `.sh` | BOM silinmiş / eklenmiş | Eski araçlar ve shebang satırları bozulur |
| `ş` (1 kod noktası) | `s` + U+0327 (NFD) | Arama ve karşılaştırmalar eşleşmez |

<!-- harfbekci-enable -->

Bu sorun özellikle Windows'ta yaygın. Örnek: [Codex on Windows: UTF-8 mojibake and patch context mismatch issues](https://community.openai.com/t/codex-on-windows-utf-8-mojibake-and-patch-context-mismatch-issues/1384116). Python'daki `ftfy` gibi genel onarıcılar var, ama hiçbiri ajanın düzenlemesine bağlanmıyor, git geçmişine bakıp yalnızca *yeni* bozulmayı ayırmıyor, Türkçeye de özel olarak bakmıyor.

## Ne yapar

- **Tespit:** UTF-8 metnin Windows-1252, Windows-1254, ISO-8859-9, ISO-8859-1 ve OEM 857/850/437 ile yanlış okunmasından doğan dizileri, iki kat kodlamayı, U+FFFD'yi, geçersiz UTF-8'i (ör. Windows-1254 kaydedilmiş dosya), BOM eklenmesini/silinmesini, satır sonu değişimini ve NFD metni bulur. Her bulgu `dosya:satır:sütun` ve bir güven puanıyla gelir.
- **Onarım:** Bozuk diziyi baytlarına geri çevirip UTF-8 olarak yeniden çözer, yalnızca tam geri dönüşü olan eşleşmeleri değiştirir. BOM'u ve satır sonlarını eski haline getirir, NFC'ye normalize eder. Varsayılan deneme modudur, `--write` ile yazar.
- **Git farkı:** `check --staged` ve `check --base <ref>` değişen dosyaları önceki sürümleriyle karşılaştırır ve yalnızca **yeni** bozulmayı raporlar. Depoda bilerek duran örnekler sizi rahatsız etmez. `restore` aynı karşılaştırmayla onarır.
- **Ajan kancaları:** Claude Code `PostToolUse` kancası, diğer ajanlar için `wrap` sarmalayıcısı, git pre-commit kancası ve SARIF yükleyebilen bir GitHub Action.
- **.editorconfig:** `charset` (`utf-8` / `utf-8-bom`) ve `end_of_line` ayarlarına uyar. `latin1` gibi UTF-8 dışı dosyalar atlanır.

## Kurulum

.NET 10 SDK gerekir.

```bash
# NuGet'ten (paket yayınlandıktan sonra)
dotnet tool install -g Harfbekci

# Kaynaktan
git clone https://github.com/Anilduz/harfbekci && cd harfbekci
dotnet pack src/Harfbekci.Cli -c Release -o ./artifacts
dotnet tool install -g Harfbekci --add-source ./artifacts
```

## Hızlı başlangıç

<!-- harfbekci-disable -->

```text
$ harfbekci check
src/Mesajlar.cs:6:33: error HB001 mojibake: Mojibake "Åž" should be "Ş" (UTF-8 read as Windows-1252). [confidence 0.99]
docs/kurulum.md:1:1: warning HB008 line-ending-churn: Every line ending changed from CRLF to LF ... [confidence 0.90]
harfbekci: 2 problem(s) in 2 file(s) (148 checked).

$ harfbekci fix src/Mesajlar.cs          # ne değişeceğini gösterir
$ harfbekci fix src/Mesajlar.cs --write  # uygular

$ harfbekci check --staged               # commit'e girecek yeni bozulmalar
$ harfbekci check --base origin/main     # bu dal main'e göre ne bozdu
$ harfbekci restore --base origin/main --write

$ harfbekci explain "GÃ¼zel Ä°stanbul"
"Ã¼" → "ü" (U+00FC, UTF-8 C3BC read as Windows-1252) confidence 0.99
"Ä°" → "İ" (U+0130, UTF-8 C4B0 read as Windows-1252) confidence 0.99
GÃ¼zel Ä°stanbul
→ Güzel İstanbul
```

<!-- harfbekci-enable -->

Mesajları Türkçe görmek için `--lang tr` ya da `HARFBEKCI_LANG=tr`.

Çıkış kodları: `0` temiz, `1` sorun var (ya da `fix` deneme modunda değişiklik bekliyor), `2` kullanım veya git hatası.

Seçenekler: `--format text|json|sarif`, `--output <dosya>`, `--sarif <dosya>`, `--exclude <glob>` (tekrarlanabilir), `--min-confidence 0.5`, `--legacy-encoding windows-1254`, `--no-nfc`, `--no-eol`, `--no-untracked`.

Bilerek bozuk metin tutan satırlar için satıra `harfbekci-ignore` yazın, bir bölüm için `harfbekci-disable` ... `harfbekci-enable` kullanın (bu README de öyle yapıyor).

## Claude Code kancası

```bash
harfbekci install claude   # .claude/settings.json içine PostToolUse kancasını ekler
```

Eklenen ayar ([`examples/claude-settings.json`](examples/claude-settings.json)):

```json
{
  "hooks": {
    "PostToolUse": [
      {
        "matcher": "Write|Edit|MultiEdit",
        "hooks": [
          { "type": "command", "command": "harfbekci hook claude --mode fix", "timeout": 30 }
        ]
      }
    ]
  }
}
```

Kanca, Claude Code'un stdin'e verdiği JSON'dan `tool_name`, `tool_input.file_path` ve `cwd` alanlarını okur. Dosyayı git'teki `HEAD` sürümüyle karşılaştırır ve [hooks belgesindeki](https://code.claude.com/docs/en/hooks) PostToolUse çıktı alanlarıyla cevap verir:

| Mod | Davranış |
|---|---|
| `fix` (varsayılan) | Onarılabilen her şeyi diske yazar, `hookSpecificOutput.additionalContext` ile Claude'a dosyayı yeniden okumasını söyler. U+FFFD gibi onarılamayan bir şey kalırsa `"decision": "block"` ve `reason` döner. |
| `block` | Dosyaya dokunmaz. `"decision": "block"` ile hangi satırın neye dönmesi gerektiğini Claude'a bildirir, düzeltmeyi Claude yapar. |
| `warn` | Yalnızca `additionalContext` ile not düşer. |

Belgeye göre PostToolUse anında araç çoktan çalışmıştır. `block` düzenlemeyi geri almaz, `reason` metni araç sonucunun yanına eklenir. Kanca bozuk girdi alırsa 1 ile çıkar; bu engellemeyen bir hatadır ve ajanı durdurmaz.

## Codex, Cursor, Gemini CLI ve diğerleri

Bu ajanlarda Claude Code'daki gibi dosya düzenleme kancası her zaman olmadığı için iki yol var:

```bash
# 1) Ajanı sarmalayın: komut bitince yalnızca onun değiştirdiği dosyalar kontrol edilir
harfbekci wrap -- codex exec "README'yi Türkçeye çevir"
harfbekci wrap --fix -- gemini -p "hata mesajlarını düzelt"

# 2) Commit öncesi engel (Cursor, Copilot, elle düzenleme, hepsi için)
harfbekci install pre-commit
```

`wrap`, komuttan önce kirli dosyaların özetini alır. Komut bitince yalnızca değişen dosyalara bakar ve her birini ajandan önceki hâliyle karşılaştırır (dosya temizse `HEAD` ile).

[pre-commit](https://pre-commit.com) kullanıyorsanız:

```yaml
repos:
  - repo: https://github.com/Anilduz/harfbekci
    rev: main
    hooks:
      - id: harfbekci   # harfbekci PATH'te olmalı: dotnet tool install -g Harfbekci
```

Kanca betiğinin kendisi [`hooks/pre-commit`](hooks/pre-commit) dosyasında.

## GitHub Action

```yaml
name: harfbekci
on: pull_request
permissions:
  contents: read
  security-events: write   # yalnızca upload-sarif için
jobs:
  encoding:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0     # karşılaştırılacak taban commit gerekli
      - uses: Anilduz/harfbekci@main
        with:
          upload-sarif: "true"
          args: --exclude "tests/**/fixtures/**"
```

Action, PR'ın taban commit'iyle karşılaştırır (`push` olayında önceki commit ile). Yalnızca PR'ın getirdiği bozulmada başarısız olur. Girdiler: `base`, `paths`, `args`, `sarif-file`, `upload-sarif`, `fail-on-findings`, `dotnet-version`. Çıktılar: `exit-code`, `sarif-file`.

## Nasıl çalışır

1. **Tablo:** Başlangıçta U+00A0–U+017F aralığındaki her karakter (tüm Türkçe harfler dahil) ve Windows noktalama işaretleri (`’ “ ” – — … €` …) UTF-8 baytlarına çevrilir, sonra her kod sayfasıyla çözülür. Bu çözümün aynı baytlara geri döndüğü doğrulanır. Geri dönmeyen eşleme tabloya girmez.
2. **Tarama:** Metin yalnızca ASCII olmayan karakterlerde, 3 ve 2 karakterlik pencerelerle taranır. Bitişik eşleşmeler tek bulguda birleşir. Onarım iki tur sürerse bulgu "double encoding" olarak işaretlenir.
3. **Güven puanı:** Windows/Latin kod sayfaları için taban 0.75, OEM için 0.5. Kelime içinde olmak, harfe dönüşmek ve Türkçe harfe dönüşmek puanı artırır. Kelime sonunda noktalamayla biten belirsiz diziler 0.3 alır. Portekizce `IRMÔ` (kapanış tırnaklı) bunun örneği, varsayılan eşik 0.5 olduğu için raporlanmaz. Tek başına `Ã`, `Å`, `Ä` hiçbir zaman eşleşmez (`NÃO`, `Ålborg`, `ÄRGER` temizdir).
4. **Taban karşılaştırması:** Git modlarında önceki sürümde aynen bulunan satırlar atlanır. BOM ve satır sonu dosya düzeyinde karşılaştırılır: tüm dosya CRLF→LF olduysa `HB008`, CRLF dosyaya LF satır girdiyse `HB009`. Çalışma ağacı karşılaştırmalarında taban `git cat-file --filters` ile alınır, bu yüzden `core.autocrlf` yanlış alarm üretmez.
5. **Onarım doğrulaması:** Onarım U+FFFD üretemez, metni kısaltmak zorundadır ve en fazla üç tur yapar. Geçersiz UTF-8 dosya, `--legacy-encoding` (varsayılan Windows-1254) ile C1 kontrol karakteri çıkmadan çözülebiliyorsa çevrilir, yoksa dokunulmaz.

### Kurallar

| Kimlik | Ad | Seviye |
|---|---|---|
| HB001 | mojibake | error |
| HB002 | double-encoding | error |
| HB003 | replacement-character (U+FFFD) | error |
| HB004 | invalid-utf8 | error |
| HB005 | bom-added | warning |
| HB006 | bom-removed | warning |
| HB007 | bom-mismatch (.editorconfig) | warning |
| HB008 | line-ending-churn | warning |
| HB009 | mixed-line-endings | warning |
| HB010 | line-ending-mismatch (.editorconfig) | warning |
| HB011 | not-nfc | warning |

## Sınırlamalar

- U+FFFD onarılamaz, asıl harf kaybolmuştur. Araç yerini gösterir, düzeltmeyi siz ya da ajan yaparsınız.
- Yalnızca UTF-8 (BOM'lu/BOM'suz) metin dosyalarına bakar. UTF-16/32 dosyalar ve ilk 8 KB'ında NUL baytı olan dosyalar atlanır. 5 MB'tan büyük dosyalar da atlanır.
- Kiril, Yunan, Arap ya da CJK metinlerin mojibake'i tabloda yok. Odak Türkçe ve Batı Avrupa dilleri.
- `.editorconfig` ayrıştırıcısı yalnızca `charset` ve `end_of_line` için yazıldı. İç içe `{}` desteklenmez.
- Düz modda (`git` karşılaştırması olmadan), `core.autocrlf=true` olan bir Windows çalışma ağacı `.editorconfig` `end_of_line = lf` ile çelişebilir. `--no-eol` kullanın ya da git modlarını tercih edin.
- Satır karşılaştırması içeriğe göredir. Bozuk bir satır taşınırsa ya da baytı baytına kopyalanırsa "eski" sayılır.

---

## English

**Harfbekci** ("letter guard" in Turkish) catches the encoding damage AI coding agents leave behind, with Turkish getting the most attention.

### The problem

<!-- harfbekci-disable -->

Agents on Windows often read UTF-8 as Windows-1252/1254 and write it back: `"Geçersiz şifre"` becomes `"GeÃ§ersiz ÅŸifre"`, `İstanbul` becomes `Ä°stanbul`, `üzüm` double-encoded becomes `ÃƒÂ¼zÃƒÂ¼m`, console output in OEM 857 turns `ılık` into `─▒l─▒k`, and some letters end up as `�` (U+FFFD). On top of that, whole files flip from CRLF to LF, BOMs appear or disappear, and macOS tooling can leave NFD text. See [this Codex thread](https://community.openai.com/t/codex-on-windows-utf-8-mojibake-and-patch-context-mismatch-issues/1384116).

<!-- harfbekci-enable -->

Generic fixers such as `ftfy` exist. None of them hook into an agent or look at git history to tell new damage from text that was already in the repo.

### What it does

- **Detects** mojibake from Windows-1252, Windows-1254, ISO-8859-9, ISO-8859-1 and OEM 857/850/437, double encoding, U+FFFD, invalid UTF-8 (e.g. a file saved as Windows-1254), BOM added/removed, line-ending churn and NFD text. Every finding has `file:line:col` and a confidence score.
- **Repairs** by round-tripping the corrupted sequence back to its bytes and decoding them as UTF-8. Only exact round trips are used. It also restores BOM and line endings and NFC-normalizes. It runs as a dry run by default; add `--write` to apply.
- **Git-aware:** `check --staged` and `check --base <ref>` compare changed files with their previous version and report only *new* corruption. `restore` repairs against that baseline.
- **Agent integration:** a Claude Code `PostToolUse` hook, a `wrap` command for other agent CLIs, a pre-commit hook and a composite GitHub Action that can upload SARIF.
- **Respects `.editorconfig`** `charset` and `end_of_line`.

### Quick start

```bash
dotnet tool install -g Harfbekci          # or build from source, see "Kurulum" above
harfbekci check                           # whole tree
harfbekci check --staged                  # what you are about to commit
harfbekci check --base origin/main        # what this branch introduced
harfbekci fix path/to/file --write        # repair
harfbekci restore --base origin/main --write
harfbekci install claude                  # add the Claude Code hook
harfbekci install pre-commit              # add the git hook
harfbekci wrap --fix -- codex exec "..."  # check what another agent CLI changed
```

Exit codes: `0` clean, `1` problems found (or `fix` would change files), `2` usage or git error. Add `--lang tr` for Turkish messages.

### Claude Code hook

`harfbekci install claude` adds a `PostToolUse` hook with matcher `Write|Edit|MultiEdit` to `.claude/settings.json` (see [`examples/claude-settings.json`](examples/claude-settings.json)). The hook reads `tool_name`, `tool_input.file_path` and `cwd` from the JSON on stdin, compares the file with its `HEAD` version and answers with the PostToolUse fields from the [hooks reference](https://code.claude.com/docs/en/hooks):

- `--mode fix` (default): writes the repairs and tells Claude through `hookSpecificOutput.additionalContext` to re-read the file. If something unfixable is left, such as U+FFFD, it returns `"decision": "block"` with a `reason`.
- `--mode block`: leaves the file alone and returns `"decision": "block"` listing each bad line and its correct text, so Claude fixes it.
- `--mode warn`: adds context only.

The tool has already run when PostToolUse fires, so `block` puts the reason next to the tool result and does not undo the edit.

### GitHub Action

See the YAML in the Turkish section above or [`examples/harfbekci-pr.yml`](examples/harfbekci-pr.yml). Check out with `fetch-depth: 0`. The action compares with the PR base commit and fails only on corruption the PR introduces. With `upload-sarif: "true"` and `security-events: write`, findings appear in code scanning.

### How detection works

The lookup table is built at startup. Every character in U+00A0–U+017F plus Windows punctuation is encoded to UTF-8 and decoded with each code page, and an entry is kept only if it round-trips. The scanner looks at 3- and 2-character windows starting at non-ASCII characters. Context drives the confidence score: matches inside words score higher, and ambiguous word-final sequences such as Portuguese `IRMÃ”` drop below the default threshold. A lone `Ã`, `Å` or `Ä` never matches, so `NÃO`, `Ålborg` and `ÄRGER` are clean. In git modes, lines that already exist in the baseline are skipped. Baselines for working-tree comparisons come from `git cat-file --filters`, so `core.autocrlf` doesn't cause false alarms.

### Limitations

- U+FFFD cannot be repaired because the original letter is gone. Harfbekci shows where it is.
- Only UTF-8 text files (with or without BOM). UTF-16/32, files with a NUL byte in the first 8 KB, and files over 5 MB are skipped.
- Mojibake of Cyrillic, Greek, Arabic or CJK text is not in the table.
- The `.editorconfig` reader only handles `charset` and `end_of_line`.
- In plain mode on Windows with `core.autocrlf=true`, the working tree may contradict `end_of_line = lf`. Use `--no-eol` or the git modes.
- A corrupted line that already existed byte for byte in the baseline counts as old.

### Development

```bash
dotnet test                         # 141 xUnit tests
python3 scripts/make_fixtures.py    # regenerate fixtures (independent Python codecs)
```

Fixtures in `tests/Harfbekci.Tests/fixtures` are byte-exact on purpose. `.gitattributes` marks them `-text`.

## Lisans / License

[MIT](LICENSE) © 2026 Anıl Düz

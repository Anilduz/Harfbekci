// harfbekci-disable: this file contains mojibake samples on purpose.
using System.Text;

namespace Harfbekci.Tests;

public class MojibakeTableTests
{
    [Theory]
    [InlineData("Ã¼", "ü")]
    [InlineData("Ã¶", "ö")]
    [InlineData("Ã§", "ç")]
    [InlineData("ÄŸ", "ğ")]
    [InlineData("Ä±", "ı")]
    [InlineData("Ä°", "İ")]
    [InlineData("ÅŸ", "ş")]
    [InlineData("Åž", "Ş")]
    [InlineData("Ã–", "Ö")]
    [InlineData("Ã‡", "Ç")]
    [InlineData("Ãœ", "Ü")]
    [InlineData("Äž", "Ğ")]
    public void Turkish_letters_read_as_windows_1252_are_in_the_table(string corrupted, string original)
    {
        Assert.True(MojibakeTable.TryGet(corrupted, out var entry));
        Assert.Equal(original, entry.Original);
    }

    [Theory]
    [InlineData("Ã©", "é")]
    [InlineData("Ã¨", "è")]
    [InlineData("Ã±", "ñ")]
    [InlineData("ÃŸ", "ß")]
    [InlineData("â€™", "\u2019")]
    [InlineData("â€œ", "\u201C")]
    [InlineData("â€“", "\u2013")]
    [InlineData("â‚¬", "€")]
    [InlineData("Â°", "°")]
    public void Western_letters_and_punctuation_are_in_the_table(string corrupted, string original)
    {
        Assert.True(MojibakeTable.TryGet(corrupted, out var entry));
        Assert.Equal(original, entry.Original);
    }

    [Theory]
    [InlineData("├╝", "ü")]
    [InlineData("─▒", "ı")]
    [InlineData("┼ş", "ş")]
    public void Oem_console_code_pages_are_covered(string corrupted, string original)
    {
        Assert.True(MojibakeTable.TryGet(corrupted, out var entry));
        Assert.Equal(original, entry.Original);
        Assert.True(entry.IsOem);
    }

    [Fact]
    public void Every_entry_round_trips_through_its_code_page()
    {
        foreach (var entry in MojibakeTable.Entries.Values)
        {
            var enc = EncodingSupport.Strict(entry.CodePage);
            Assert.Equal(Encoding.UTF8.GetBytes(entry.Original), enc.GetBytes(entry.Corrupted));
        }
    }

    [Fact]
    public void Entries_never_start_with_ascii_so_plain_text_cannot_match()
    {
        Assert.All(MojibakeTable.Entries.Keys, k => Assert.True(k[0] >= 0x80, k));
        Assert.All(MojibakeTable.Entries.Keys, k => Assert.InRange(k.Length, 2, MojibakeTable.MaxLength));
    }

    [Theory]
    [InlineData("1254", 1254)]
    [InlineData("cp1252", 1252)]
    [InlineData("windows-1254", 1254)]
    [InlineData("iso-8859-9", 28599)]
    [InlineData("latin5", 28599)]
    public void Encoding_names_are_parsed(string name, int codePage)
    {
        Assert.Equal(codePage, EncodingSupport.Parse(name)!.CodePage);
    }
}

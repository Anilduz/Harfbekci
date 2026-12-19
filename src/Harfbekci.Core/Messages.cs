namespace Harfbekci;

/// <summary>Very small two-language message catalog. English is the default; Turkish with --lang tr or HARFBEKCI_LANG=tr.</summary>
public static class Messages
{
    public static string Language { get; set; } = DetectDefault();

    private static string DetectDefault()
    {
        var env = Environment.GetEnvironmentVariable("HARFBEKCI_LANG");
        return string.Equals(env, "tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
    }

    public static bool Tr => Language == "tr";

    public static string T(string en, string tr) => Tr ? tr : en;
}

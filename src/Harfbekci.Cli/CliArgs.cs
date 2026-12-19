namespace Harfbekci.Cli;

/// <summary>Tiny argument parser: command, positionals, --flag, --key value, --key=value and "--" passthrough.</summary>
internal sealed class CliArgs
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "base", "format", "output", "sarif", "min-confidence", "exclude", "legacy-encoding", "lang", "mode", "settings", "command",
    };

    private static readonly HashSet<string> FlagOptions = new(StringComparer.Ordinal)
    {
        "staged", "write", "no-nfc", "no-eol", "no-untracked", "force", "fix",
    };

    public string Command { get; private set; } = "";
    public List<string> Positionals { get; } = [];
    public List<string> Passthrough { get; } = [];
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public bool Has(string flag) => _flags.Contains(flag);

    public string? Get(string key) => _values.TryGetValue(key, out var v) ? v[^1] : null;

    public IReadOnlyList<string> GetAll(string key) => _values.TryGetValue(key, out var v) ? v : [];

    public static CliArgs Parse(string[] args)
    {
        var result = new CliArgs();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                result.Passthrough.AddRange(args.Skip(i + 1));
                break;
            }

            if (result.Command.Length == 0 && !arg.StartsWith("--", StringComparison.Ordinal) || arg is "--help" or "-h" or "--version" && result.Command.Length == 0)
            {
                result.Command = arg;
                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
            {
                var name = arg[2..];
                string? value = null;
                var eq = name.IndexOf('=');
                if (eq >= 0)
                {
                    value = name[(eq + 1)..];
                    name = name[..eq];
                }

                if (FlagOptions.Contains(name))
                {
                    result._flags.Add(name);
                }
                else if (ValueOptions.Contains(name))
                {
                    if (value is null)
                    {
                        if (i + 1 >= args.Length)
                        {
                            throw new ArgumentException($"--{name} needs a value");
                        }

                        value = args[++i];
                    }

                    if (!result._values.TryGetValue(name, out var list))
                    {
                        result._values[name] = list = [];
                    }

                    list.Add(value);
                }
                else if (name is "help")
                {
                    result.Command = "help";
                }
                else
                {
                    throw new ArgumentException($"unknown option --{name}");
                }

                continue;
            }

            result.Positionals.Add(arg);
        }

        return result;
    }
}

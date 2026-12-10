namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Splits command-line arguments into positional arguments, repeatable options and flags.
/// </summary>
/// <remarks>
/// An option takes the next argument as its value. A flag takes no value. Any other argument that
/// starts with <c>--</c> is reported by <see cref="Error"/>.
/// </remarks>
internal sealed class CliArguments
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    /// <summary>
    /// Parses <paramref name="args"/> with the option names in <paramref name="options"/> and the flag names in <paramref name="flags"/>.
    /// </summary>
    public CliArguments(IReadOnlyList<string> args, IReadOnlySet<string> options, IReadOnlySet<string> flags)
    {
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (options.Contains(arg))
            {
                if (i + 1 >= args.Count)
                {
                    Error ??= $"Option {arg} requires a value.";
                    break;
                }

                if (!_options.TryGetValue(arg, out List<string>? values))
                {
                    values = [];
                    _options[arg] = values;
                }

                values.Add(args[++i]);
            }
            else if (flags.Contains(arg))
            {
                _flags.Add(arg);
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
            {
                Error ??= $"Unknown option {arg}.";
            }
            else
            {
                Positional.Add(arg);
            }
        }
    }

    /// <summary>
    /// The positional arguments in order.
    /// </summary>
    public List<string> Positional { get; } = [];

    /// <summary>
    /// A description of the first parse error, or <see langword="null"/>.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Returns the last value of <paramref name="option"/>, or <see langword="null"/> if absent.
    /// </summary>
    public string? Value(string option) => _options.TryGetValue(option, out List<string>? values) ? values[^1] : null;

    /// <summary>
    /// Returns all values of <paramref name="option"/>, splitting comma-separated values.
    /// </summary>
    public IReadOnlyList<string> Values(string option) =>
        _options.TryGetValue(option, out List<string>? values)
            ? values.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList()
            : [];

    /// <summary>
    /// Returns whether <paramref name="flag"/> is present.
    /// </summary>
    public bool Has(string flag) => _flags.Contains(flag);
}

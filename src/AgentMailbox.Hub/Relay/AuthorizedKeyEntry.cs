namespace AgentMailbox.Hub.Relay;

/// <summary>
/// A key line of an <c>authorized_keys</c> file.
/// </summary>
/// <param name="Line">The line number, counted from 1.</param>
/// <param name="Options">The options of the line in order, with the value of a quoted option unescaped, or <see langword="null"/> for an option without a value.</param>
/// <param name="KeyType">The key type, such as <c>ssh-ed25519</c>.</param>
/// <param name="Fingerprint">The SHA256 fingerprint of the key.</param>
internal sealed record AuthorizedKeyEntry(int Line, IReadOnlyList<KeyValuePair<string, string?>> Options, string KeyType, string Fingerprint)
{
    /// <summary>
    /// Returns whether the line has the option <paramref name="name"/>. Option names are case-insensitive, as in sshd.
    /// </summary>
    public bool Has(string name) => Options.Any(option => string.Equals(option.Key, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns the value of the option <paramref name="name"/>, or <see langword="null"/> if the line lacks it.
    /// </summary>
    public string? Value(string name) =>
        Options.FirstOrDefault(option => string.Equals(option.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>
    /// Parses the lines of an <c>authorized_keys</c> file. Comments, empty lines and lines that are not a key are skipped.
    /// </summary>
    public static IReadOnlyList<AuthorizedKeyEntry> Parse(IEnumerable<string> lines)
    {
        var entries = new List<AuthorizedKeyEntry>();
        int number = 0;
        foreach (string raw in lines)
        {
            number++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (TryParse(number, line) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    private static AuthorizedKeyEntry? TryParse(int number, string line)
    {
        // A line is "[options] keytype base64 [comment]". The options end at the first whitespace outside double quotes.
        IReadOnlyList<KeyValuePair<string, string?>> options = [];
        string rest = line;
        string first = line.Split((char[])[' ', '\t'], 2)[0];
        if (!SshPublicKey.KeyTypes.Contains(first))
        {
            int end = OptionsEnd(line);
            if (end < 0)
            {
                return null;
            }

            options = ParseOptions(line[..end]);
            rest = line[end..].TrimStart();
        }

        string[] fields = rest.Split((char[])[' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 2 || !SshPublicKey.KeyTypes.Contains(fields[0]) || SshPublicKey.Fingerprint(fields[1]) is not { } fingerprint)
        {
            return null;
        }

        return new AuthorizedKeyEntry(number, options, fields[0], fingerprint);
    }

    private static int OptionsEnd(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted && c == '\\' && i + 1 < line.Length)
            {
                i++;
            }
            else if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && (c == ' ' || c == '\t'))
            {
                return i;
            }
        }

        return -1;
    }

    private static List<KeyValuePair<string, string?>> ParseOptions(string text)
    {
        var options = new List<KeyValuePair<string, string?>>();
        int i = 0;
        while (i < text.Length)
        {
            int nameStart = i;
            while (i < text.Length && text[i] != '=' && text[i] != ',')
            {
                i++;
            }

            string name = text[nameStart..i];
            string? value = null;
            if (i < text.Length && text[i] == '=')
            {
                i++;
                var builder = new System.Text.StringBuilder();
                bool quoted = i < text.Length && text[i] == '"';
                if (quoted)
                {
                    i++;
                }

                while (i < text.Length && (quoted ? text[i] != '"' : text[i] != ','))
                {
                    // sshd unescapes only \" inside a quoted value.
                    if (quoted && text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '"')
                    {
                        i++;
                    }

                    builder.Append(text[i]);
                    i++;
                }

                if (quoted && i < text.Length)
                {
                    i++;
                }

                value = builder.ToString();
            }

            options.Add(new KeyValuePair<string, string?>(name, value));
            if (i < text.Length && text[i] == ',')
            {
                i++;
            }
        }

        return options;
    }
}

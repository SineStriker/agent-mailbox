namespace AgentMailbox.Hub.Relay;

/// <summary>
/// Checks the relay lines of an <c>authorized_keys</c> file against the machines of the hub without modifying the file,
/// see <c>docs/Design.md</c> section 10.
/// </summary>
internal static class AuthorizedKeysCheck
{
    private sealed record RelayLine(AuthorizedKeyEntry Entry, string Machine, string DataDirectory);

    /// <summary>
    /// Checks the lines of an <c>authorized_keys</c> file.
    /// </summary>
    /// <param name="machines">The registered machines and the fingerprints of their public keys, or <see langword="null"/> for a machine registered with a token.</param>
    /// <param name="dataDirectory">The data directory of this hub.</param>
    /// <param name="lines">The lines of the file.</param>
    /// <returns>The results, ordered by machine and line.</returns>
    public static IReadOnlyList<KeyFinding> Check(IReadOnlyDictionary<string, string?> machines, string dataDirectory, IEnumerable<string> lines)
    {
        IReadOnlyList<AuthorizedKeyEntry> entries = AuthorizedKeyEntry.Parse(lines);
        string home = Normalize(dataDirectory);
        var relays = new List<RelayLine>();
        foreach (AuthorizedKeyEntry entry in entries)
        {
            if (entry.Value("command") is { } command && TryParseRelay(command, out string? machine, out string? data))
            {
                relays.Add(new RelayLine(entry, machine, data));
            }
        }

        var findings = new List<KeyFinding>();
        foreach (RelayLine relay in relays)
        {
            if (Normalize(relay.DataDirectory) != home)
            {
                findings.Add(Finding(KeyState.OtherHub, relay));
            }
            else if (!machines.ContainsKey(relay.Machine))
            {
                findings.Add(Finding(KeyState.Orphan, relay));
            }
            else if (!relay.Entry.Has("restrict"))
            {
                findings.Add(Finding(KeyState.Unrestricted, relay));
            }
        }

        foreach ((string machine, string? registered) in machines)
        {
            List<RelayLine> own = relays.Where(r => r.Machine == machine && Normalize(r.DataDirectory) == home).ToList();
            if (registered is null)
            {
                // A machine registered with a token, or with a key before fingerprints were recorded.
                findings.AddRange(own.Where(r => r.Entry.Has("restrict")).Select(r => Finding(KeyState.Unverified, r)));
                continue;
            }

            RelayLine? match = own.FirstOrDefault(r => r.Entry.Fingerprint == registered);
            if (match is not null)
            {
                if (match.Entry.Has("restrict"))
                {
                    findings.Add(Finding(KeyState.Installed, match));
                }
            }
            else if (own.Count > 0)
            {
                findings.AddRange(own.Select(r => Finding(KeyState.Mismatch, r)));
            }
            else
            {
                findings.Add(new KeyFinding(KeyState.Missing, machine, null, registered));
            }
        }

        // A key of a machine that also appears without a forced command opens a shell for whoever holds the private key.
        var keyOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (RelayLine relay in relays)
        {
            keyOwners.TryAdd(relay.Entry.Fingerprint, relay.Machine);
        }

        foreach ((string machine, string? registered) in machines)
        {
            if (registered is not null)
            {
                keyOwners.TryAdd(registered, machine);
            }
        }

        foreach (AuthorizedKeyEntry entry in entries)
        {
            if (!entry.Has("command") && keyOwners.TryGetValue(entry.Fingerprint, out string? owner))
            {
                findings.Add(new KeyFinding(KeyState.ShellAccess, owner, entry.Line, entry.Fingerprint));
            }
        }

        return findings.OrderBy(f => f.Machine, StringComparer.Ordinal).ThenBy(f => f.Line ?? 0).ToList();
    }

    /// <summary>
    /// Returns the state that summarizes the results of one machine: a danger first, then a mismatch, a missing line,
    /// an unverified line and an installed line. Returns <see langword="null"/> if no result concerns the machine.
    /// </summary>
    public static string? Summary(IEnumerable<KeyFinding> findings, string machine)
    {
        string[] order = [KeyState.ShellAccess, KeyState.Unrestricted, KeyState.Mismatch, KeyState.Missing, KeyState.Unverified, KeyState.Installed];
        var states = findings.Where(f => f.Machine == machine).Select(f => f.State).ToHashSet();
        return order.FirstOrDefault(states.Contains);
    }

    /// <summary>
    /// Recognizes the forced command that <see cref="AuthorizedKeyLine.Create"/> writes:
    /// <c>'&lt;hub&gt;' relay --machine &lt;id&gt; --data '&lt;dir&gt;'</c>. The program path is not compared,
    /// because a wrapper may start <c>mailbox-hub</c>.
    /// </summary>
    internal static bool TryParseRelay(string command, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? machine,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? dataDirectory)
    {
        machine = null;
        dataDirectory = null;
        List<string>? words = SplitWords(command);
        if (words is null || words.Count < 2 || words[1] != "relay")
        {
            return false;
        }

        for (int i = 2; i + 1 < words.Count; i++)
        {
            if (words[i] == "--machine")
            {
                machine = words[++i];
            }
            else if (words[i] == "--data")
            {
                dataDirectory = words[++i];
            }
        }

        return machine is not null && dataDirectory is not null;
    }

    /// <summary>
    /// Splits a command into words, with single quotes as in sh. Returns <see langword="null"/> if a quote is not closed.
    /// </summary>
    private static List<string>? SplitWords(string command)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        bool inWord = false;
        for (int i = 0; i < command.Length; i++)
        {
            char c = command[i];
            if (c == '\'')
            {
                int end = command.IndexOf('\'', i + 1);
                if (end < 0)
                {
                    return null;
                }

                word.Append(command, i + 1, end - i - 1);
                inWord = true;
                i = end;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                }
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }

        if (inWord)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static KeyFinding Finding(string state, RelayLine relay) => new(state, relay.Machine, relay.Entry.Line, relay.Entry.Fingerprint);
}

using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Addressing;

/// <summary>
/// Identifies an agent on a machine, written as <c>agent@machine</c>.
/// </summary>
[JsonConverter(typeof(AgentAddressJsonConverter))]
public readonly record struct AgentAddress
{
    /// <summary>
    /// Initializes an address from validated parts.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown if <paramref name="agent"/> or <paramref name="machine"/> is not a valid identifier.
    /// </exception>
    public AgentAddress(string agent, string machine)
    {
        if (!Identifier.IsValid(agent))
        {
            throw new ArgumentException($"Invalid agent name '{agent}'.", nameof(agent));
        }

        if (!Identifier.IsValid(machine))
        {
            throw new ArgumentException($"Invalid machine identifier '{machine}'.", nameof(machine));
        }

        Agent = agent;
        Machine = machine;
    }

    /// <summary>
    /// The agent name, for example <c>claude</c>.
    /// </summary>
    public string Agent { get; }

    /// <summary>
    /// The machine identifier, for example <c>ws1</c>.
    /// </summary>
    public string Machine { get; }

    /// <summary>
    /// Parses an address in the form <c>agent@machine</c>.
    /// </summary>
    /// <returns>
    /// The parsed address if <paramref name="text"/> is well formed, otherwise <see langword="null"/>.
    /// </returns>
    public static AgentAddress? TryParse(string? text)
    {
        if (text is null)
        {
            return null;
        }

        int at = text.IndexOf('@');
        if (at < 0 || at != text.LastIndexOf('@'))
        {
            return null;
        }

        string agent = text[..at];
        string machine = text[(at + 1)..];
        if (!Identifier.IsValid(agent) || !Identifier.IsValid(machine))
        {
            return null;
        }

        return new AgentAddress(agent, machine);
    }

    /// <summary>
    /// Parses an address in the form <c>agent@machine</c>.
    /// </summary>
    /// <exception cref="FormatException">Thrown if <paramref name="text"/> is malformed.</exception>
    public static AgentAddress Parse(string text) =>
        TryParse(text) ?? throw new FormatException($"Invalid agent address '{text}'.");

    /// <summary>
    /// Returns the address in the form <c>agent@machine</c>.
    /// </summary>
    public override string ToString() => $"{Agent}@{Machine}";
}

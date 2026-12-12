using System.Globalization;
using System.Security.Cryptography;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The appearances of agents in the console, see <c>docs/Review.md</c> section 8.5.
/// </summary>
internal sealed partial class HubStore
{
    private const string AppearanceSchema = """
        CREATE TABLE IF NOT EXISTS agent_appearances (
            address TEXT PRIMARY KEY,
            color INTEGER NOT NULL,
            display_name TEXT,
            icon TEXT
        );
        """;

    /// <summary>
    /// Returns the addresses that have an appearance, which are the senders of stored messages and the agents whose
    /// appearance was changed, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> AppearanceAddresses()
    {
        lock (_lock)
        {
            return Ids("SELECT address FROM agent_appearances ORDER BY address", []);
        }
    }

    /// <summary>
    /// Returns the appearance of an agent. An agent without a stored appearance has the first color and no display name or icon.
    /// </summary>
    public AgentAppearance FindAppearance(string address)
    {
        lock (_lock)
        {
            return Appearance(address);
        }
    }

    /// <summary>
    /// Replaces the appearance of an agent. The caller validates the values with <see cref="AgentAppearanceRules"/>.
    /// </summary>
    public void SetAppearance(string address, AgentAppearance appearance)
    {
        lock (_lock)
        {
            Run(
                """
                INSERT INTO agent_appearances (address, color, display_name, icon) VALUES ($address, $color, $name, $icon)
                ON CONFLICT (address) DO UPDATE SET color = excluded.color, display_name = excluded.display_name, icon = excluded.icon
                """,
                ("$address", address),
                ("$color", appearance.Color.ToString(CultureInfo.InvariantCulture)),
                ("$name", appearance.DisplayName),
                ("$icon", appearance.Icon));
        }
    }

    /// <summary>
    /// Records an appearance with a random color for <paramref name="address"/> if the address has none.
    /// </summary>
    /// <remarks>The caller holds the lock and a transaction.</remarks>
    private void RecordAppearance(string address) =>
        Run("INSERT OR IGNORE INTO agent_appearances (address, color) VALUES ($address, $color)",
            ("$address", address), ("$color", RandomNumberGenerator.GetInt32(AgentAppearanceRules.Colors).ToString(CultureInfo.InvariantCulture)));

    /// <remarks>The caller holds the lock.</remarks>
    private AgentAppearance Appearance(string address)
    {
        using SqliteCommand command = Command("SELECT color, display_name, icon FROM agent_appearances WHERE address = $address", ("$address", address));
        using SqliteDataReader reader = command.ExecuteReader();
        // The first color is returned if the row is missing, because the appearance only affects display.
        return reader.Read()
            ? new AgentAppearance(reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(0), reader.IsDBNull(2) ? null : reader.GetString(2))
            : new AgentAppearance(null, 0, null);
    }
}

/// <summary>
/// The appearance of an agent in the console, see <c>docs/Review.md</c> section 8.5.
/// </summary>
/// <param name="DisplayName">The display name, or <see langword="null"/> to show the address only.</param>
/// <param name="Color">The index of the avatar color in the palette of the console.</param>
/// <param name="Icon">The name of a preset avatar image of the console, or <see langword="null"/> for the initial.</param>
internal sealed record AgentAppearance(string? DisplayName, int Color, string? Icon);

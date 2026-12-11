using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the recorded key fingerprints of machines on the SSH transport, see <c>docs/Design.md</c> section 10.
/// </summary>
public sealed class HubStoreMachineKeyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-keys-").FullName;

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void MachineKeys_ReturnsFingerprintOnlyForSshMachines()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddMachine("ws1", "hash-1"));
        Assert.True(store.AddMachine("win1", "hash-2", "SHA256:abc"));

        Assert.Equal(new Dictionary<string, string?> { ["win1"] = "SHA256:abc", ["ws1"] = null }, store.MachineKeys());
    }

    [Fact]
    public void Open_DatabaseWithoutFingerprints_KeepsMachines()
    {
        using (var store = new HubStore(DatabasePath))
        {
            Assert.True(store.AddMachine("ws1", "hash-1"));
        }

        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE machines DROP COLUMN ssh_key_sha256;";
            command.ExecuteNonQuery();
        }

        using var reopened = new HubStore(DatabasePath);

        Assert.Equal(new Dictionary<string, string?> { ["ws1"] = null }, reopened.MachineKeys());
        Assert.True(reopened.AddMachine("win1", "hash-2", "SHA256:abc"));
        Assert.Equal("SHA256:abc", reopened.MachineKeys()["win1"]);
    }
}

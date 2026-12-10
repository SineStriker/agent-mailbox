using System.Globalization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

internal sealed partial class HubStore
{
    /// <summary>
    /// Appends a routed file operation to the audit log.
    /// </summary>
    public void AddFileAudit(FileAuditRecord record)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                INSERT INTO file_audit (at, source, agent, target, root, operation, path, result, sha256, previous_sha256, destination, write_id)
                VALUES ($at, $source, $agent, $target, $root, $operation, $path, $result, $sha256, $previous, $destination, $write)
                """,
                ("$at", record.At.ToString("O", CultureInfo.InvariantCulture)),
                ("$source", record.Source),
                ("$agent", record.Agent),
                ("$target", record.Target),
                ("$root", record.Root),
                ("$operation", record.Operation),
                ("$path", record.Path),
                ("$result", record.Result),
                ("$sha256", record.Sha256),
                ("$previous", record.PreviousSha256),
                ("$destination", record.Destination),
                ("$write", record.WriteId));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Returns the latest <paramref name="limit"/> audit records, newest first.
    /// </summary>
    public IReadOnlyList<FileAuditRecord> FileAudit(int limit)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT at, source, agent, target, root, operation, path, result, sha256, previous_sha256, destination, write_id FROM file_audit ORDER BY id DESC LIMIT $limit",
                ("$limit", limit.ToString(CultureInfo.InvariantCulture)));
            using SqliteDataReader reader = command.ExecuteReader();
            var records = new List<FileAuditRecord>();
            while (reader.Read())
            {
                records.Add(new FileAuditRecord(
                    DateTimeOffset.Parse(reader.GetString(0), CultureInfo.InvariantCulture),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11)));
            }

            return records;
        }
    }
}

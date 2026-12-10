using System.Text;
using System.Text.Json;

namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// Appends file operations to <c>audit.log</c> in the data directory, one JSON object per line.
/// </summary>
/// <remarks>
/// On Unix the file is created with mode <c>0600</c>. Writes are serialized, therefore lines of
/// concurrent operations do not interleave.
/// </remarks>
internal sealed class AuditLog
{
    private readonly string _path;
    private readonly DaemonLog _log;
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a log that appends to <paramref name="path"/>.
    /// </summary>
    public AuditLog(string path, DaemonLog log)
    {
        _path = path;
        _log = log;
    }

    /// <summary>
    /// Appends <paramref name="entry"/>. A failure to write is reported to the daemon log and does not fail the operation.
    /// </summary>
    public void Append(AuditEntry entry)
    {
        byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, AuditJsonContext.Default.AuditEntry) + "\n");
        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        lock (_lock)
        {
            try
            {
                using var stream = new FileStream(_path, options);
                stream.Write(line);
            }
            catch (IOException ex)
            {
                _log.Warn($"Cannot write the audit log: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                _log.Warn($"Cannot write the audit log: {ex.Message}");
            }
        }
    }
}

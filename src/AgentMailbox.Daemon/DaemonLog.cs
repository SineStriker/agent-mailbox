using System.Globalization;

namespace AgentMailbox.Daemon;

/// <summary>
/// Writes timestamped log lines.
/// </summary>
/// <remarks>
/// The daemon avoids <c>Microsoft.Extensions.Logging</c> to keep the Native AOT binary small. Writes are serialized.
/// </remarks>
internal sealed class DaemonLog
{
    private readonly TextWriter _writer;
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a log that writes to <paramref name="writer"/>.
    /// </summary>
    public DaemonLog(TextWriter writer)
    {
        _writer = writer;
    }

    /// <summary>
    /// A log that discards all lines.
    /// </summary>
    public static DaemonLog Null { get; } = new(TextWriter.Null);

    /// <summary>
    /// Writes an informational line.
    /// </summary>
    public void Info(string text) => Write("info", text);

    /// <summary>
    /// Writes a warning line.
    /// </summary>
    public void Warn(string text) => Write("warn", text);

    private void Write(string level, string text)
    {
        string time = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        lock (_lock)
        {
            _writer.WriteLine($"{time} [{level}] {text}");
            _writer.Flush();
        }
    }
}

using System.Globalization;

namespace AgentMailbox.Daemon;

/// <summary>
/// Writes timestamped log lines to a writer, usually standard error, and optionally to a log file.
/// </summary>
/// <remarks>
/// Writes are serialized. A failed write to the file does not stop the daemon, and the line still reaches the writer.
/// </remarks>
internal sealed class DaemonLog : IDisposable
{
    private readonly TextWriter _writer;
    private readonly LogFile? _file;
    private readonly Lock _lock = new();
    private bool _fileFailed;

    /// <summary>
    /// Initializes a log that writes to <paramref name="writer"/> and, if given, to <paramref name="file"/>, which the log then owns.
    /// </summary>
    public DaemonLog(TextWriter writer, LogFile? file = null)
    {
        _writer = writer;
        _file = file;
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
        string line = $"{time} [{level}] {text}";
        lock (_lock)
        {
            _writer.WriteLine(line);
            _writer.Flush();
            if (_file is null || _fileFailed)
            {
                return;
            }

            try
            {
                _file.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Reported once; later lines reach the writer only.
                _fileFailed = true;
                _writer.WriteLine($"{time} [warn] Stopped writing the log file: {ex.Message}");
                _writer.Flush();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _file?.Dispose();
        }
    }
}

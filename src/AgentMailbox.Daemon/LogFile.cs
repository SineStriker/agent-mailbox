using System.Text;

namespace AgentMailbox.Daemon;

/// <summary>
/// Appends lines to the daemon log file and rotates it when it exceeds <see cref="MaxBytes"/>, see <c>docs/Design.md</c> section 5.3.
/// </summary>
/// <remarks>
/// The caller serializes writes. On Unix the file is created with mode <c>0600</c>, and an existing file is restricted to that mode.
/// </remarks>
internal sealed class LogFile : IDisposable
{
    /// <summary>
    /// The size above which the log rotates to <c>&lt;path&gt;.1</c>.
    /// </summary>
    public const long DefaultMaxBytes = 10 * 1024 * 1024;

    private readonly string _path;
    private FileStream _stream;
    private StreamWriter _writer;

    private LogFile(string path, long maxBytes)
    {
        _path = path;
        MaxBytes = maxBytes;
        (_stream, _writer) = Open(path);
    }

    /// <summary>
    /// The size above which the log rotates.
    /// </summary>
    public long MaxBytes { get; }

    /// <summary>
    /// Opens the log at <paramref name="path"/> for appending, and creates its directory if necessary.
    /// </summary>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The file or its directory is not accessible.</exception>
    public static LogFile Open(string path, long maxBytes = DefaultMaxBytes)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return new LogFile(path, maxBytes);
    }

    /// <summary>
    /// Appends <paramref name="line"/> and a line break, rotating the file first if it already exceeds <see cref="MaxBytes"/>.
    /// </summary>
    public void WriteLine(string line)
    {
        if (_stream.Length > MaxBytes)
        {
            Rotate();
        }

        _writer.WriteLine(line);
        _writer.Flush();
    }

    /// <inheritdoc />
    public void Dispose() => _writer.Dispose();

    private void Rotate()
    {
        _writer.Dispose();
        File.Move(_path, _path + ".1", overwrite: true);
        (_stream, _writer) = Open(_path);
    }

    private static (FileStream Stream, StreamWriter Writer) Open(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.Append,
            Access = FileAccess.Write,
            // Other processes may read the log while the daemon runs, and rotation renames it.
            Share = FileShare.Read | FileShare.Delete,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(path, options);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stream.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return (stream, new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)));
    }
}

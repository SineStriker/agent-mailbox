using System.Runtime.Versioning;

namespace AgentMailbox.Daemon.Tests;

/// <summary>
/// Tests the daemon log file and the log that writes to it.
/// </summary>
public sealed class LogFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-log-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string LogPath => Path.Combine(_dir, "state", "agent-mailbox", "mailboxd.log");

    [Fact]
    public void Open_CreatesDirectoryAndAppends()
    {
        using (LogFile file = LogFile.Open(LogPath))
        {
            file.WriteLine("first");
        }

        using (LogFile file = LogFile.Open(LogPath))
        {
            file.WriteLine("second");
        }

        Assert.Equal(["first", "second"], ReadLines(LogPath));
    }

    [Fact]
    public void WriteLine_IsReadableWhileOpen()
    {
        using LogFile file = LogFile.Open(LogPath);
        file.WriteLine("visible");

        Assert.Equal(["visible"], ReadLines(LogPath));
    }

    [Fact]
    public void WriteLine_RotatesAboveMaxBytesAndKeepsOneOldFile()
    {
        using LogFile file = LogFile.Open(LogPath, maxBytes: 10);
        file.WriteLine("0123456789a");
        file.WriteLine("second");
        file.WriteLine("third");
        file.WriteLine("fourth");

        Assert.Equal(["fourth"], ReadLines(LogPath));
        Assert.Equal(["second", "third"], ReadLines(LogPath + ".1"));
        Assert.False(File.Exists(LogPath + ".2"));
    }

    [Fact]
    public void Open_RestrictsModeToOwner()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes do not apply on Windows.");
        }
        else
        {
            CheckModes();
        }
    }

    [UnsupportedOSPlatform("windows")]
    private void CheckModes()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        File.WriteAllText(LogPath, "");
        File.SetUnixFileMode(LogPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        using (LogFile.Open(LogPath))
        {
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(LogPath));
        using (LogFile file = LogFile.Open(LogPath, maxBytes: 0))
        {
            file.WriteLine("a");
            file.WriteLine("b");
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(LogPath));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(LogPath + ".1"));
    }

    [Fact]
    public void DaemonLog_WritesToWriterAndFile()
    {
        var writer = new StringWriter();
        using (var log = new DaemonLog(writer, LogFile.Open(LogPath)))
        {
            log.Info("hello");
            log.Warn("careful");
        }

        string[] lines = ReadLines(LogPath);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("[info] hello", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("[warn] careful", lines[1], StringComparison.Ordinal);
        Assert.Equal(lines, writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void DaemonLog_KeepsWritingToWriterAfterFileFailure()
    {
        // A directory in place of the rotated file makes the rotation fail.
        Directory.CreateDirectory(LogPath + ".1");
        File.WriteAllText(Path.Combine(LogPath + ".1", "keep"), "");
        var writer = new StringWriter();
        using (var log = new DaemonLog(writer, LogFile.Open(LogPath, maxBytes: 0)))
        {
            log.Info("one");
            log.Info("two");
            log.Info("three");
        }

        string output = writer.ToString();
        Assert.Contains("[info] three", output, StringComparison.Ordinal);
        Assert.Single(output.Split(Environment.NewLine), line => line.Contains("Stopped writing the log file", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLines(LogPath), line => line.Contains("three", StringComparison.Ordinal));
    }

    private static string[] ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        // The log ends lines with the line break of the platform.
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}

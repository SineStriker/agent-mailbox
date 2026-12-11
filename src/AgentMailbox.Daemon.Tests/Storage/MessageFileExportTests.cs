using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Daemon.Tests.Storage;

public sealed class MessageFileExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-export-").FullName;
    private readonly StringWriter _logText = new();
    private readonly MessageFileExport _export;

    public MessageFileExportTests()
    {
        _export = new MessageFileExport(Path.Combine(_dir, "data"), new DaemonLog(_logText));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MailMessage Message(string subject = "subject", string body = "body\n")
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Kind = MessageKind.Task,
            Subject = subject,
            Body = body,
            CreatedAt = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero),
        };
    }

    [Fact]
    public void Format_WritesFrontMatterAndBody()
    {
        MailMessage message = Message() with
        {
            InReplyTo = MessageId.New(),
            Cc = [AgentAddress.Parse("dsh@ws1")],
            Refs = [new FileReference("gpu2:repo/a.py", "ab12")],
        };

        string text = MessageFileExport.Format(message);

        Assert.Equal(
            $"""
            ---
            id: "{message.Id}"
            thread: "{message.Thread}"
            in_reply_to: "{message.InReplyTo}"
            from: "claude@ws1"
            to: ["codex@gpu2"]
            cc: ["dsh@ws1"]
            kind: "task"
            subject: "subject"
            created_at: "2026-12-10T08:00:00.0000000+00:00"
            refs:
              - path: "gpu2:repo/a.py"
                sha256: "ab12"
            ---

            body

            """.ReplaceLineEndings("\n"),
            text);
    }

    [Fact]
    public void Format_OmitsEmptyOptionalFieldsAndEndsWithNewline()
    {
        string text = MessageFileExport.Format(Message(body: "no newline"));

        Assert.DoesNotContain("in_reply_to:", text);
        Assert.DoesNotContain("cc:", text);
        Assert.DoesNotContain("refs:", text);
        Assert.EndsWith("---\n\nno newline\n", text);
    }

    [Theory]
    [InlineData("a \"quoted\" \\ value", "\"a \\\"quoted\\\" \\\\ value\"")]
    [InlineData("line\nbreak\r\tend", "\"line\\nbreak\\r\\tend\"")]
    [InlineData("bell\u0007 nel\u0085 ls\u2028", "\"bell\\u0007 nel\\u0085 ls\\u2028\"")]
    [InlineData("中文", "\"中文\"")]
    public void Quote_EscapesSpecialCharacters(string value, string expected)
    {
        Assert.Equal(expected, MessageFileExport.Quote(value));
    }

    [Fact]
    public void Format_FieldWithLineBreak_CannotEndFrontMatter()
    {
        MailMessage message = Message() with { Refs = [new FileReference("x\n---\ninjected: \"1\"", "ab")] };

        string[] lines = MessageFileExport.Format(message).Split('\n');

        Assert.Equal(2, lines.Count(line => line == "---"));
        Assert.DoesNotContain(lines, line => line.StartsWith("injected:", StringComparison.Ordinal));
    }

    [Fact]
    public void WriteInbox_WritesFileUnderAgent()
    {
        MailMessage message = Message();

        _export.WriteInbox(message, "codex");

        string path = _export.InboxPath("codex", message.Id);
        Assert.Equal(Path.Combine(_dir, "data", "inbox", "codex", message.Id + ".md"), path);
        Assert.Equal(MessageFileExport.Format(message), File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "data", "tmp")));
    }

    [Fact]
    public void WriteOutgoing_MovesBetweenFolders()
    {
        MailMessage message = Message();

        _export.WriteOutgoing(message, OutgoingFolder.Queued);
        Assert.True(File.Exists(_export.OutgoingPath(OutgoingFolder.Queued, message.Id)));

        _export.WriteOutgoing(message, OutgoingFolder.Sent);
        Assert.False(File.Exists(_export.OutgoingPath(OutgoingFolder.Queued, message.Id)));
        Assert.True(File.Exists(_export.OutgoingPath(OutgoingFolder.Sent, message.Id)));

        _export.WriteOutgoing(message, OutgoingFolder.Rejected);
        Assert.False(File.Exists(_export.OutgoingPath(OutgoingFolder.Sent, message.Id)));
        Assert.True(File.Exists(_export.OutgoingPath(OutgoingFolder.Rejected, message.Id)));
    }

    [Fact]
    public void WriteOutgoing_MissingFolder_StillRemovesTheOtherExports()
    {
        // No message has been queued, so the queued folder does not exist when the sent export is removed.
        MailMessage message = Message();

        _export.WriteOutgoing(message, OutgoingFolder.Sent);
        _export.WriteOutgoing(message, OutgoingFolder.Rejected);

        Assert.False(File.Exists(_export.OutgoingPath(OutgoingFolder.Sent, message.Id)));
        Assert.True(File.Exists(_export.OutgoingPath(OutgoingFolder.Rejected, message.Id)));
        Assert.Equal("", _logText.ToString());
    }

    [Fact]
    public void WriteInbox_OnlyIfMissing_KeepsExistingFile()
    {
        MailMessage message = Message();
        _export.WriteInbox(message, "codex");
        string path = _export.InboxPath("codex", message.Id);
        File.WriteAllText(path, "edited");

        _export.WriteInbox(message, "codex", onlyIfMissing: true);
        Assert.Equal("edited", File.ReadAllText(path));

        _export.WriteInbox(message, "codex");
        Assert.Equal(MessageFileExport.Format(message), File.ReadAllText(path));
    }

    [Theory]
    [InlineData("../../escape", "codex")]
    [InlineData("01JZZZZZZZZZZZZZZZZZZZZZZZ/x", "codex")]
    [InlineData("valid", "../escape")]
    public void WriteInbox_PathSegmentEscape_WritesNothing(string id, string agent)
    {
        MailMessage message = Message() with { Id = id == "valid" ? MessageId.New() : id };

        _export.WriteInbox(message, agent);

        Assert.Empty(Directory.GetFiles(_dir, "*", SearchOption.AllDirectories));
        Assert.Contains("Skipped the export", _logText.ToString());
    }

    [Fact]
    public void WriteOutgoing_InvalidIdentifier_LeavesOutsideFileUntouched()
    {
        // Every outgoing folder resolves "../../victim" to the same file outside the export root.
        // Without the check, the export overwrites the file and then deletes it as a stale copy.
        string victim = Path.Combine(_dir, "victim.md");
        File.WriteAllText(victim, "victim");
        MailMessage message = Message() with { Id = "../../victim" };

        _export.WriteOutgoing(message, OutgoingFolder.Sent);

        Assert.Equal("victim", File.ReadAllText(victim));
        Assert.Contains("Skipped the export", _logText.ToString());
    }

    [Fact]
    public void Write_UnwritableRoot_LogsWarningWithoutThrowing()
    {
        string root = Path.Combine(_dir, "file");
        File.WriteAllText(root, "");
        var export = new MessageFileExport(root, new DaemonLog(_logText));

        export.WriteInbox(Message(), "codex");

        Assert.Contains("Cannot export message", _logText.ToString());
    }

    [Fact]
    public void Write_CreatesOwnerOnlyFilesAndDirectories()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes do not apply on Windows.");
            return;
        }

        MailMessage message = Message();

        _export.WriteInbox(message, "codex");

        const UnixFileMode ownerAll = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_export.InboxPath("codex", message.Id)));
        Assert.Equal(ownerAll, File.GetUnixFileMode(Path.Combine(_dir, "data", "inbox", "codex")));
        Assert.Equal(ownerAll, File.GetUnixFileMode(Path.Combine(_dir, "data", "tmp")));
    }
}

using System.Globalization;
using System.Text;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// Exports messages as Markdown files in the Maildir-style layout of <c>docs/Design.md</c> section 5.3.
/// </summary>
/// <remarks>
/// <para>
/// The layout is <c>inbox/&lt;agent&gt;/&lt;id&gt;.md</c> for received messages and
/// <c>queued/</c>, <c>sent/</c> or <c>rejected/</c> followed by <c>&lt;id&gt;.md</c> for outgoing messages.
/// Each file starts with a YAML front matter block that holds the header fields, followed by the body.
/// </para>
/// <para>
/// The files are a read-only copy for the owner. The SQLite store remains authoritative, and a failed
/// export is logged without failing the store operation. Delivery and read states are not exported.
/// </para>
/// <para>
/// A file is written to <c>tmp/</c> first and then renamed, therefore a reader never observes a partial file.
/// </para>
/// </remarks>
internal sealed class MessageFileExport
{
    private const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode ExportFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string _root;
    private readonly DaemonLog _log;

    /// <summary>
    /// Initializes an export into <paramref name="root"/>.
    /// </summary>
    public MessageFileExport(string root, DaemonLog log)
    {
        _root = root;
        _log = log;
    }

    /// <summary>
    /// Returns the path of the exported file of a received message.
    /// </summary>
    public string InboxPath(string agent, string messageId) => Path.Combine(_root, "inbox", agent, messageId + ".md");

    /// <summary>
    /// Returns the path of the exported file of an outgoing message in <paramref name="folder"/>.
    /// </summary>
    public string OutgoingPath(OutgoingFolder folder, string messageId) => Path.Combine(_root, FolderName(folder), messageId + ".md");

    /// <summary>
    /// Writes the file of a message received by <paramref name="agent"/>.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="agent">The receiving agent on this machine.</param>
    /// <param name="onlyIfMissing">Whether an existing file is kept.</param>
    public void WriteInbox(MailMessage message, string agent, bool onlyIfMissing = false)
    {
        // The identifier and the agent name become path segments. The hub validates messages, but a
        // compromised hub could deliver an identifier such as "../../.bashrc", therefore both are checked here.
        if (!CheckPathSegments(message.Id, agent))
        {
            return;
        }

        string target = InboxPath(agent, message.Id);
        if (onlyIfMissing && File.Exists(target))
        {
            return;
        }

        TryWrite(message, target);
    }

    /// <summary>
    /// Writes the file of an outgoing message into <paramref name="folder"/> and removes it from the other outgoing folders.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="folder">The folder that matches the state of the message.</param>
    /// <param name="onlyIfMissing">Whether an existing file in <paramref name="folder"/> is kept.</param>
    public void WriteOutgoing(MailMessage message, OutgoingFolder folder, bool onlyIfMissing = false)
    {
        if (!CheckPathSegments(message.Id, message.From.Agent))
        {
            return;
        }

        string target = OutgoingPath(folder, message.Id);
        if (!(onlyIfMissing && File.Exists(target)) && !TryWrite(message, target))
        {
            return;
        }

        // Each folder is handled separately, so that a failure in one folder does not keep a stale file in another.
        foreach (OutgoingFolder other in Enum.GetValues<OutgoingFolder>().Where(f => f != folder))
        {
            try
            {
                File.Delete(OutgoingPath(other, message.Id));
            }
            catch (DirectoryNotFoundException)
            {
                // A folder that does not exist contains no previous export.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Cannot remove the previous export of message {message.Id}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Returns the file contents for <paramref name="message"/>.
    /// </summary>
    public static string Format(MailMessage message)
    {
        var text = new StringBuilder();
        text.Append("---\n");
        AppendField(text, "id", message.Id);
        AppendField(text, "thread", message.Thread);
        if (message.InReplyTo is not null)
        {
            AppendField(text, "in_reply_to", message.InReplyTo);
        }

        AppendField(text, "from", message.From.ToString());
        AppendList(text, "to", message.To);
        if (message.Cc.Count > 0)
        {
            AppendList(text, "cc", message.Cc);
        }

        AppendField(text, "kind", MessageKindText.Format(message.Kind));
        AppendField(text, "subject", message.Subject);
        AppendField(text, "created_at", message.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        if (message.Refs.Count > 0)
        {
            text.Append("refs:\n");
            foreach (FileReference reference in message.Refs)
            {
                text.Append("  - path: ").Append(Quote(reference.Path)).Append('\n');
                text.Append("    sha256: ").Append(Quote(reference.Sha256)).Append('\n');
            }
        }

        text.Append("---\n\n");
        text.Append(message.Body);
        if (message.Body.Length > 0 && !message.Body.EndsWith('\n'))
        {
            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// Returns <paramref name="value"/> as a YAML double-quoted scalar.
    /// </summary>
    /// <remarks>
    /// Line breaks and control characters are escaped, therefore a value cannot end the front matter block or add a field.
    /// </remarks>
    public static string Quote(string value)
    {
        var text = new StringBuilder(value.Length + 2);
        text.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                case < ' ' or '\u007f' or '\u0085' or '\u2028' or '\u2029':
                    text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    text.Append(c);
                    break;
            }
        }

        text.Append('"');
        return text.ToString();
    }

    private static string FolderName(OutgoingFolder folder) => folder switch
    {
        OutgoingFolder.Queued => "queued",
        OutgoingFolder.Sent => "sent",
        OutgoingFolder.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(folder)),
    };

    private static void AppendField(StringBuilder text, string name, string value) =>
        text.Append(name).Append(": ").Append(Quote(value)).Append('\n');

    private static void AppendList(StringBuilder text, string name, IEnumerable<AgentAddress> addresses) =>
        text.Append(name).Append(": [").AppendJoin(", ", addresses.Select(a => Quote(a.ToString()))).Append("]\n");

    private bool CheckPathSegments(string messageId, string agent)
    {
        if (MessageId.IsValid(messageId) && Identifier.IsValid(agent))
        {
            return true;
        }

        _log.Warn($"Skipped the export of a message with an invalid identifier or agent name: {Quote(messageId)}, {Quote(agent)}");
        return false;
    }

    private bool TryWrite(MailMessage message, string target)
    {
        string tmpDirectory = Path.Combine(_root, "tmp");
        string tmp = Path.Combine(tmpDirectory, $"{message.Id}.{Guid.NewGuid():N}.md");
        try
        {
            CreateDirectory(tmpDirectory);
            CreateDirectory(Path.GetDirectoryName(target)!);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = ExportFileMode;
            }

            using (var writer = new StreamWriter(tmp, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), options))
            {
                writer.Write(Format(message));
            }

            File.Move(tmp, target, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Cannot export message {message.Id} to {target}: {ex.Message}");
            try
            {
                File.Delete(tmp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The temporary file is left behind. It does not affect the exported folders.
            }

            return false;
        }
    }

    private static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, DirectoryMode);
        }
    }
}

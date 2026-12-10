namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// A reference from a message to a file, in the form <c>machine:root/relative/path</c>.
/// </summary>
/// <param name="Path">The remote path of the file.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of the file contents when the message was created.</param>
public sealed record FileReference(string Path, string Sha256);

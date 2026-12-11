namespace AgentMailbox.Hub.Relay;

/// <summary>
/// A result of <see cref="AuthorizedKeysCheck"/>, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <param name="State">One of the constants of <see cref="KeyState"/>.</param>
/// <param name="Machine">The machine that the result concerns.</param>
/// <param name="Line">The line of <c>authorized_keys</c>, or <see langword="null"/> if the result concerns a missing line.</param>
/// <param name="Fingerprint">The fingerprint of the key of the line, or the registered fingerprint of a missing line.</param>
internal sealed record KeyFinding(string State, string Machine, int? Line, string? Fingerprint);

/// <summary>
/// The states of <see cref="KeyFinding"/>.
/// </summary>
internal static class KeyState
{
    public const string Installed = "installed";
    public const string Missing = "missing";
    public const string Mismatch = "mismatch";
    public const string Unverified = "unverified";
    public const string Orphan = "orphan";
    public const string OtherHub = "other_hub";
    public const string Unrestricted = "unrestricted";
    public const string ShellAccess = "shell_access";

    /// <summary>
    /// Returns whether the state allows more than the forced relay command.
    /// </summary>
    public static bool IsDanger(string state) => state is Unrestricted or ShellAccess;
}

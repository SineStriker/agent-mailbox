using AgentMailbox.Hub.Relay;

namespace AgentMailbox.Hub.Tests.Relay;

public sealed class AuthorizedKeysCheckTests
{
    // Two public keys and the fingerprints that ssh-keygen -lf printed for them. The private keys were discarded.
    private const string KeyA = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIBdj5yXu3BURNWMyHG4adJRZbNMDRH9qTU8s+GJqZBDo a";
    private const string FingerprintA = "SHA256:bt/lXerSYkVsb6g9vytGsJCLioI0lO+rRjONP8kM0ro";
    private const string KeyB = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIJ3NGNkBmZM2hvk4VIpuYTUzv+9wi0HEjqmhQCxpVYEb b";
    private const string FingerprintB = "SHA256:hxsw5u2PMRsV+DJMBb0qdmNNBZFxCktNnA9ML/jjZXc";
    private const string Data = "/srv/hub";

    private static string Line(string key, string machine, string data = Data) =>
        AuthorizedKeyLine.Create(key, machine, "/opt/hub/mailbox-hub", data);

    private static IReadOnlyList<KeyFinding> Check(Dictionary<string, string?> machines, params string[] lines) =>
        AuthorizedKeysCheck.Check(machines, Data, lines);

    private static (string State, string Machine, int? Line) Short(KeyFinding finding) => (finding.State, finding.Machine, finding.Line);

    [Fact]
    public void Fingerprint_MatchesSshKeygen()
    {
        Assert.Equal(FingerprintA, AuthorizedKeyLine.Fingerprint(KeyA));
        Assert.Equal(FingerprintB, AuthorizedKeyLine.Fingerprint(KeyB + "\n"));
    }

    [Fact]
    public void Fingerprint_OfPrivateKeyOrGarbage_IsRejected()
    {
        Assert.Throws<FormatException>(() => AuthorizedKeyLine.Fingerprint("-----BEGIN OPENSSH PRIVATE KEY-----\nabc\n-----END OPENSSH PRIVATE KEY-----"));
        Assert.Throws<FormatException>(() => AuthorizedKeyLine.Fingerprint("ssh-ed25519 not-base64!"));
    }

    [Fact]
    public void Parse_ReadsQuotedOptionsWithSpacesCommasAndEscapedQuotes()
    {
        IReadOnlyList<AuthorizedKeyEntry> entries = AuthorizedKeyEntry.Parse(
        [
            "# comment",
            "",
            KeyA,
            $"from=\"10.0.0.1,10.0.0.2\",command=\"echo \\\"a b\\\", c\",no-pty {KeyB}",
            "garbage line",
        ]);

        Assert.Equal(2, entries.Count);
        Assert.Equal((3, FingerprintA), (entries[0].Line, entries[0].Fingerprint));
        Assert.Empty(entries[0].Options);
        Assert.Equal(4, entries[1].Line);
        Assert.Equal("10.0.0.1,10.0.0.2", entries[1].Value("from"));
        Assert.Equal("echo \"a b\", c", entries[1].Value("COMMAND"));
        Assert.True(entries[1].Has("no-pty"));
        Assert.Equal(FingerprintB, entries[1].Fingerprint);
    }

    [Fact]
    public void LineOfMachineAdd_IsInstalled()
    {
        IReadOnlyList<KeyFinding> findings = Check(new() { ["win1"] = FingerprintA, ["wsl1"] = null }, Line(KeyA, "win1"));

        Assert.Equal([(KeyState.Installed, "win1", (int?)1)], findings.Select(Short));
        Assert.Equal(KeyState.Installed, AuthorizedKeysCheck.Summary(findings, "win1"));
        Assert.Null(AuthorizedKeysCheck.Summary(findings, "wsl1"));
    }

    [Fact]
    public void LineWithWrapperProgramAndTrailingSlash_IsInstalled()
    {
        string line = Line(KeyA, "win1", Data + "/").Replace("/opt/hub/mailbox-hub", "/home/u/bin/mailbox-hub-wrapper", StringComparison.Ordinal);

        Assert.Equal(KeyState.Installed, Check(new() { ["win1"] = FingerprintA }, line).Single().State);
    }

    [Fact]
    public void RegisteredKeyWithoutLine_IsMissing()
    {
        Assert.Equal([(KeyState.Missing, "win1", (int?)null)], Check(new() { ["win1"] = FingerprintA }, KeyB).Select(Short));
    }

    [Fact]
    public void LineWithOtherKey_IsMismatch()
    {
        Assert.Equal([(KeyState.Mismatch, "win1", (int?)1)], Check(new() { ["win1"] = FingerprintA }, Line(KeyB, "win1")).Select(Short));
    }

    [Fact]
    public void LineOfRemovedMachine_IsOrphan()
    {
        Assert.Equal([(KeyState.Orphan, "old", (int?)1)], Check([], Line(KeyA, "old")).Select(Short));
    }

    [Fact]
    public void LineOfOtherDataDirectory_IsOtherHub()
    {
        IReadOnlyList<KeyFinding> findings = Check(new() { ["win1"] = FingerprintA }, Line(KeyA, "win1", "/srv/other"));

        Assert.Equal([(KeyState.Missing, "win1", (int?)null), (KeyState.OtherHub, "win1", 1)], findings.Select(Short));
    }

    [Fact]
    public void LineWithoutRestrict_IsUnrestrictedAndNotInstalled()
    {
        string line = Line(KeyA, "win1")["restrict,".Length..];

        IReadOnlyList<KeyFinding> findings = Check(new() { ["win1"] = FingerprintA }, line);

        Assert.Equal([(KeyState.Unrestricted, "win1", (int?)1)], findings.Select(Short));
        Assert.True(KeyState.IsDanger(findings[0].State));
    }

    [Fact]
    public void RegisteredKeyAlsoWithoutForcedCommand_IsShellAccess()
    {
        IReadOnlyList<KeyFinding> findings = Check(new() { ["win1"] = FingerprintA }, Line(KeyA, "win1"), KeyA);

        Assert.Equal([(KeyState.Installed, "win1", (int?)1), (KeyState.ShellAccess, "win1", 2)], findings.Select(Short));
        Assert.Equal(KeyState.ShellAccess, AuthorizedKeysCheck.Summary(findings, "win1"));
    }

    [Fact]
    public void RegisteredKeyWithOnlyPlainLine_IsMissingAndShellAccess()
    {
        IReadOnlyList<KeyFinding> findings = Check(new() { ["win1"] = FingerprintA }, $"no-pty {KeyA}");

        Assert.Equal([(KeyState.Missing, "win1", (int?)null), (KeyState.ShellAccess, "win1", 1)], findings.Select(Short));
    }

    [Fact]
    public void KeyOfUnregisteredRelayLineAlsoWithoutForcedCommand_IsShellAccess()
    {
        IReadOnlyList<KeyFinding> findings = Check([], KeyB, Line(KeyB, "old"));

        Assert.Contains((KeyState.ShellAccess, "old", (int?)1), findings.Select(Short));
    }

    [Fact]
    public void UnrelatedLoginKey_IsNotReported()
    {
        Assert.Equal([(KeyState.Installed, "win1", (int?)2)], Check(new() { ["win1"] = FingerprintA }, KeyB, Line(KeyA, "win1")).Select(Short));
    }

    [Fact]
    public void LineOfMachineWithoutRecordedKey_IsUnverified()
    {
        Assert.Equal([(KeyState.Unverified, "win1", (int?)1)], Check(new() { ["win1"] = null }, Line(KeyA, "win1")).Select(Short));
    }

    [Theory]
    [InlineData("'/x' relay --machine win1 --data '/srv/hub'", true)]
    [InlineData("/x relay --data /srv/hub --machine win1", true)]
    [InlineData("'/x' relay --machine win1", false)]
    [InlineData("'/x' serve --machine win1 --data '/srv/hub'", false)]
    [InlineData("'/x relay --machine win1 --data /srv/hub", false)]
    public void TryParseRelay_RecognizesForcedCommand(string command, bool expected)
    {
        Assert.Equal(expected, AuthorizedKeysCheck.TryParseRelay(command, out _, out _));
    }
}

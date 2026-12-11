using System.Text;

using AgentMailbox.Daemon.Notification;

namespace AgentMailbox.Daemon.Tests.Notification;

public sealed class DesktopNotifierTests
{
    private const string Text = "2 review items pending on ws1. Review them with mailbox review.";

    [Fact]
    public void Text_ContainsCountAndMachineOnly()
    {
        Assert.Equal(Text, DesktopNotifier.Text("ws1", 2));
        Assert.Equal("1 review item pending on gpu2. Review them with mailbox review.", DesktopNotifier.Text("gpu2", 1));
    }

    [Fact]
    public void WakeFailureText_ContainsCountAgentAndMachineOnly()
    {
        Assert.Equal("3 unread messages for codex on win1. The wake command failed. Read them with mailbox inbox --as codex.",
            DesktopNotifier.WakeFailureText("win1", "codex", 3));
        Assert.StartsWith("1 unread message for", DesktopNotifier.WakeFailureText("win1", "codex", 1), StringComparison.Ordinal);

        // The text passes the check that every notification program applies.
        Assert.NotNull(DesktopNotifier.Command(DesktopNotifier.WakeFailureText("win1", "codex", 3), wsl: false, _ => "/usr/bin/notify-send"));
    }

    [Fact]
    public void Command_Linux_UsesNotifySend()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The command depends on the platform.");

        (string program, IReadOnlyList<string> arguments) = DesktopNotifier.Command(Text, wsl: false, p => p == "notify-send" ? "/usr/bin/notify-send" : null)!.Value;

        Assert.Equal("/usr/bin/notify-send", program);
        Assert.Equal(["--app-name", "agent-mailbox", "agent-mailbox", Text], arguments);
    }

    [Fact]
    public void Command_LinuxWithoutNotifySend_ReturnsNull()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The command depends on the platform.");
        Assert.Null(DesktopNotifier.Command(Text, wsl: false, _ => null));
    }

    [Fact]
    public void Command_Wsl_ShowsToastThroughPowerShell()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The command depends on the platform.");

        (string program, IReadOnlyList<string> arguments) = DesktopNotifier.Command(Text, wsl: true, p => p == "powershell.exe" ? "/c/powershell.exe" : null)!.Value;

        Assert.Equal("/c/powershell.exe", program);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-EncodedCommand"], arguments.Take(3));
        string script = Encoding.Unicode.GetString(Convert.FromBase64String(arguments[3]));
        Assert.Contains($"<text>{Text}</text>", script, StringComparison.Ordinal);
        Assert.Contains("ToastNotificationManager", script, StringComparison.Ordinal);
        Assert.StartsWith("$ErrorActionPreference = 'Stop'", script, StringComparison.Ordinal);
        Assert.Contains("$ProgressPreference = 'SilentlyContinue'", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Command_Windows_ShowsToastThroughPowerShell()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The command depends on the platform.");

        const string PowerShell = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";
        (string program, IReadOnlyList<string> arguments) = DesktopNotifier.Command(Text, wsl: false, p => p == "powershell.exe" ? PowerShell : null)!.Value;

        Assert.Equal(PowerShell, program);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-EncodedCommand"], arguments.Take(3));
        string script = Encoding.Unicode.GetString(Convert.FromBase64String(arguments[3]));
        Assert.StartsWith("$ErrorActionPreference = 'Stop'", script, StringComparison.Ordinal);
        Assert.Contains("$ProgressPreference = 'SilentlyContinue'", script, StringComparison.Ordinal);
        Assert.Contains($"<text>{Text}</text>", script, StringComparison.Ordinal);
        Assert.Contains("ToastNotificationManager", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("it's")]
    [InlineData("a \"b\"")]
    [InlineData("<b>")]
    [InlineData("a & b")]
    [InlineData("a\\b")]
    [InlineData("a\nb")]
    public void Command_TextWithQuotesOrMarkup_Throws(string text) =>
        Assert.Throws<ArgumentException>(() => DesktopNotifier.Command(text, wsl: true, _ => "/c/powershell.exe"));
}

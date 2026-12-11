using System.Runtime.CompilerServices;

using AgentMailbox.Daemon.Notification;

namespace AgentMailbox.Daemon.Tests.Notification;

/// <summary>
/// Tests the layout of <c>NOTIFYICONDATAW</c> that <see cref="NotifyIcon"/> passes to shell32.
/// </summary>
public sealed class NotifyIconDataTests
{
    [Fact]
    public void Size_MatchesNotifyIconDataWOfWindowsVistaAndLater()
    {
        // sizeof(NOTIFYICONDATAW) with hBalloonIcon: 976 bytes in a 64-bit process, 956 bytes in a 32-bit process.
        Assert.Equal(IntPtr.Size == 8 ? 976 : 956, Unsafe.SizeOf<NotifyIconData>());
    }

    [Fact]
    public unsafe void Copy_TruncatesSoThatTheTerminatingNullFits()
    {
        var data = default(NotifyIconData);

        NotifyIconData.Copy(data.InfoTitle, 64, new string('x', 100));
        Assert.Equal(new string('x', 63), new string(data.InfoTitle));

        NotifyIconData.Copy(data.Tip, 128, "agent-mailbox (ws1)");
        Assert.Equal("agent-mailbox (ws1)", new string(data.Tip));
    }
}

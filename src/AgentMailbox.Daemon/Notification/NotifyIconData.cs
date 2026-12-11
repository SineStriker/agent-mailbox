using System.Runtime.InteropServices;

namespace AgentMailbox.Daemon.Notification;

/// <summary>
/// <c>NOTIFYICONDATAW</c> of shell32, in the layout of Windows Vista and later, see <see cref="NotifyIcon"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NotifyIconData
{
    public uint Size;
    public nint Window;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State;
    public uint StateMask;
    public fixed char Info[256];
    public uint TimeoutOrVersion;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid Item;
    public nint BalloonIcon;

    /// <summary>
    /// Copies <paramref name="text"/> into a fixed buffer of <paramref name="capacity"/> characters, truncated so that the terminating null fits.
    /// </summary>
    public static void Copy(char* buffer, int capacity, string text)
    {
        int length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(buffer, capacity));
        buffer[length] = '\0';
    }
}

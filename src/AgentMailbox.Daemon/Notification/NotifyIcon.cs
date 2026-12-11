using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentMailbox.Daemon.Notification;

/// <summary>
/// A notification area icon that shows notifications through <c>Shell_NotifyIcon</c>, see <c>docs/Design.md</c> section 7.3.
/// </summary>
/// <remarks>
/// A dedicated thread owns a hidden window, which receives the messages of the icon, and runs its message loop. Other threads
/// queue a notification and post a message to the window. The icon is added again when Explorer restarts, which the shell
/// reports with the <c>TaskbarCreated</c> message, and removed when the instance is disposed.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class NotifyIcon : IDisposable
{
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;
    private const uint NiifInfo = 0x1;
    private const uint WmDestroy = 0x2;
    private const uint WmClose = 0x10;
    private const uint WmApp = 0x8000;
    private const uint WmShow = WmApp + 1;
    private const uint WmIcon = WmApp + 2;
    private const nint IdiApplication = 32512;
    private const string ClassName = "AgentMailboxNotifyIcon";

    /// <summary>
    /// The only instance, which receives the messages of the window. A daemon creates at most one icon.
    /// </summary>
    private static NotifyIcon? s_current;

    private readonly string _tip;
    private readonly ConcurrentQueue<(string Title, string Text)> _queue = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private Exception? _startError;
    private uint _taskbarCreated;
    private nint _window;

    /// <summary>
    /// Creates the window and adds the icon with the tooltip <paramref name="tip"/>.
    /// </summary>
    /// <exception cref="Win32Exception">Thrown if the window or the icon cannot be created.</exception>
    /// <exception cref="InvalidOperationException">Thrown if an icon already exists.</exception>
    public NotifyIcon(string tip)
    {
        if (Interlocked.CompareExchange(ref s_current, this, null) is not null)
        {
            throw new InvalidOperationException("The daemon already has a notification area icon.");
        }

        _tip = tip;
        _thread = new Thread(Run) { IsBackground = true, Name = "notify-icon" };
        _thread.Start();
        _ready.Wait();
        if (_startError is not null)
        {
            s_current = null;
            throw _startError;
        }
    }

    /// <summary>
    /// Queues a notification. The window shows it on its own thread.
    /// </summary>
    public void Show(string title, string text)
    {
        _queue.Enqueue((title, text));
        if (PostMessageW(Volatile.Read(ref _window), WmShow, 0, 0) == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not post the notification to the window of the notification area icon.");
        }
    }

    public void Dispose()
    {
        nint window = Interlocked.Exchange(ref _window, 0);
        if (window != 0)
        {
            PostMessageW(window, WmClose, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(5));
        }

        Interlocked.CompareExchange(ref s_current, null, this);
        _ready.Dispose();
    }

    /// <summary>
    /// Returns the data with the fields shared by every call of <c>Shell_NotifyIcon</c>.
    /// </summary>
    internal static NotifyIconData Data(nint window)
    {
        var data = default(NotifyIconData);
        data.Size = (uint)sizeof(NotifyIconData);
        data.Window = window;
        data.Id = 1;
        return data;
    }

    private void Run()
    {
        try
        {
            nint instance = GetModuleHandleW(null);
            fixed (char* className = ClassName)
            fixed (char* taskbarCreated = "TaskbarCreated")
            {
                var windowClass = default(WindowClass);
                windowClass.Size = (uint)sizeof(WindowClass);
                windowClass.WindowProcedure = &WindowProcedure;
                windowClass.Instance = instance;
                windowClass.ClassName = className;
                if (RegisterClassExW(&windowClass) == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not register the window class of the notification area icon.");
                }

                _taskbarCreated = RegisterWindowMessageW(taskbarCreated);

                // A hidden top-level window, unlike a message-only window, receives the TaskbarCreated broadcast.
                nint window = CreateWindowExW(0, className, className, 0, 0, 0, 0, 0, 0, 0, instance, 0);
                if (window == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not create the window of the notification area icon.");
                }

                Volatile.Write(ref _window, window);
                AddIcon(window);
            }
        }
        catch (Exception ex)
        {
            _startError = ex;
            nint window = Interlocked.Exchange(ref _window, 0);
            if (window != 0)
            {
                DestroyWindow(window);
            }

            _ready.Set();
            return;
        }

        _ready.Set();
        Message message;
        while (GetMessageW(&message, 0, 0, 0) > 0)
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }

    private void AddIcon(nint window)
    {
        NotifyIconData data = Data(window);
        data.Flags = NifMessage | NifIcon | NifTip;
        data.CallbackMessage = WmIcon;
        data.Icon = LoadIconW(0, IdiApplication);
        NotifyIconData.Copy(data.Tip, 128, _tip);
        if (ShellNotifyIconW(NimAdd, &data) == 0)
        {
            throw new Win32Exception("Could not add the notification area icon. The shell may not be running in this session.");
        }
    }

    private void ShowQueued(nint window)
    {
        while (_queue.TryDequeue(out (string Title, string Text) item))
        {
            NotifyIconData data = Data(window);
            data.Flags = NifInfo;
            data.InfoFlags = NiifInfo;
            NotifyIconData.Copy(data.InfoTitle, 64, item.Title);
            NotifyIconData.Copy(data.Info, 256, item.Text);
            ShellNotifyIconW(NimModify, &data);
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProcedure(nint window, uint message, nint wParam, nint lParam)
    {
        NotifyIcon? icon = s_current;
        if (icon is not null)
        {
            if (message == WmShow)
            {
                icon.ShowQueued(window);
                return 0;
            }

            if (message == icon._taskbarCreated && message != 0)
            {
                try
                {
                    icon.AddIcon(window);
                }
                catch (Win32Exception)
                {
                    // The next notification fails as well; the daemon keeps running without the icon.
                }

                return 0;
            }

            if (message == WmClose)
            {
                NotifyIconData data = Data(window);
                ShellNotifyIconW(NimDelete, &data);
                DestroyWindow(window);
                return 0;
            }
        }

        if (message == WmDestroy)
        {
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProcW(window, message, wParam, lParam);
    }

    /// <summary>
    /// <c>WNDCLASSEXW</c> of user32.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> WindowProcedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* ClassName;
        public nint SmallIcon;
    }

    /// <summary>
    /// <c>MSG</c> of user32.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static partial int ShellNotifyIconW(uint message, NotifyIconData* data);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetModuleHandleW(char* moduleName);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WindowClass* windowClass);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint RegisterWindowMessageW(char* name);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(
        uint exStyle, char* className, char* windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(Message* message, nint window, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    private static partial int TranslateMessage(Message* message);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(Message* message);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int PostMessageW(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int exitCode);

    [LibraryImport("user32.dll")]
    private static partial nint LoadIconW(nint instance, nint name);
}

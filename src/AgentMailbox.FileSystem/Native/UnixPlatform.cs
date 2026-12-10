using System.Runtime.InteropServices;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// The constants of the C library that differ between Unix platforms.
/// </summary>
/// <remarks>
/// The Linux x64 values were verified with the C compiler of the development machine. The Linux
/// arm64 values follow <c>arch/arm64/include/uapi/asm/fcntl.h</c> and the macOS values follow
/// <c>sys/fcntl.h</c>, <c>sys/errno.h</c> and <c>sys/dirent.h</c> of the macOS SDK. The arm64 and
/// macOS values have not been run on those platforms.
/// </remarks>
/// <param name="NonBlock">The value of <c>O_NONBLOCK</c>.</param>
/// <param name="Directory">The value of <c>O_DIRECTORY</c>.</param>
/// <param name="NoFollow">The value of <c>O_NOFOLLOW</c>.</param>
/// <param name="CloseOnExec">The value of <c>O_CLOEXEC</c>.</param>
/// <param name="LoopError">The value of <c>ELOOP</c>, returned when <c>O_NOFOLLOW</c> meets a symbolic link.</param>
/// <param name="DirentTypeOffset">The offset of <c>d_type</c> in <c>struct dirent</c>.</param>
/// <param name="DirentNameOffset">The offset of <c>d_name</c> in <c>struct dirent</c>.</param>
/// <param name="Create">The value of <c>O_CREAT</c>.</param>
/// <param name="Exclusive">The value of <c>O_EXCL</c>.</param>
/// <param name="IsMacOS">Whether the platform is macOS, which provides <c>fstat</c> instead of <c>statx</c>, and <c>renameatx_np</c> instead of <c>renameat2</c>.</param>
internal sealed record UnixPlatform(int NonBlock, int Directory, int NoFollow, int CloseOnExec, int LoopError, int DirentTypeOffset, int DirentNameOffset,
    int Create, int Exclusive, bool IsMacOS = false)
{
    /// <summary>
    /// The constants of macOS on arm64.
    /// </summary>
    public static readonly UnixPlatform MacOS = new(NonBlock: 0x4, Directory: 0x100000, NoFollow: 0x100, CloseOnExec: 0x1000000,
        LoopError: 62, DirentTypeOffset: 20, DirentNameOffset: 21, Create: 0x200, Exclusive: 0x800, IsMacOS: true);

    /// <summary>
    /// Returns the constants of Linux on <paramref name="architecture"/>, which is x64 or arm64.
    /// </summary>
    public static UnixPlatform ForLinux(Architecture architecture) => architecture == Architecture.Arm64
        ? new(NonBlock: 0x800, Directory: 0x4000, NoFollow: 0x8000, CloseOnExec: 0x80000, LoopError: 40, DirentTypeOffset: 18, DirentNameOffset: 19,
            Create: 0x40, Exclusive: 0x80)
        : new(NonBlock: 0x800, Directory: 0x10000, NoFollow: 0x20000, CloseOnExec: 0x80000, LoopError: 40, DirentTypeOffset: 18, DirentNameOffset: 19,
            Create: 0x40, Exclusive: 0x80);
}

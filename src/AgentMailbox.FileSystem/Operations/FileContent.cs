using System.Security.Cryptography;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// Reads and hashes the content of open files.
/// </summary>
internal static class FileContent
{
    /// <summary>
    /// Returns the lowercase hexadecimal SHA-256 of the first <paramref name="size"/> bytes of the file.
    /// </summary>
    public static string Hash(SafeFileHandle handle, long size)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81_920];
        long offset = 0;
        while (offset < size)
        {
            int read = RandomAccess.Read(handle, buffer.AsSpan(0, (int)Math.Min(buffer.Length, size - offset)), offset);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
            offset += read;
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// Returns the lowercase hexadecimal SHA-256 of <paramref name="content"/>.
    /// </summary>
    public static string Hash(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>
    /// Fills <paramref name="buffer"/> from the file starting at <paramref name="offset"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.IOError"/> if the file ends before the buffer is full.</exception>
    public static void ReadExactly(SafeFileHandle handle, byte[] buffer, long offset)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = RandomAccess.Read(handle, buffer.AsSpan(total), offset + total);
            if (read == 0)
            {
                throw new FileSystemException(FileSystemErrorCode.IOError, "The file became shorter while it was read.");
            }

            total += read;
        }
    }
}

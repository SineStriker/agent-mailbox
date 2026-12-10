using System.Security.Cryptography;
using System.Text;

using AgentMailbox.FileSystem.Native;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.IO;
using AgentMailbox.Foundation.Text;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// Implements the write operations of <c>docs/FileTool.md</c> section 11 on one root.
/// </summary>
/// <remarks>
/// <para>
/// Every path is checked against the deny list before any file is touched, and every directory is
/// opened from the root one component at a time without following symbolic links. A symbolic link
/// is never written, replaced, moved or deleted, and no operation creates one.
/// </para>
/// <para>
/// A file is written by creating a temporary file in the same directory and renaming it over the
/// target. The rename replaces the directory entry only, therefore a hard link elsewhere keeps its
/// content. The write operations of this process on one root are serialized, therefore concurrent
/// requests cannot interleave their checks and renames.
/// </para>
/// </remarks>
public sealed class FileWriter
{
    private const string TemporaryPrefix = ".mailbox-";
    private const string TemporarySuffix = ".tmp";
    private const UnixFileMode PermissionBits = (UnixFileMode)0x1FF;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly FileRoot _root;
    private readonly FileLimits _limits;
    private readonly NativeFileAccess _native;

    /// <summary>
    /// Initializes a writer for <paramref name="root"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Unsupported"/> if file operations are not supported on this platform.</exception>
    public FileWriter(FileRoot root, FileLimits limits)
        : this(root, limits, NativeFileAccess.Current)
    {
    }

    internal FileWriter(FileRoot root, FileLimits limits, NativeFileAccess native)
    {
        _root = root;
        _limits = limits;
        _native = native;
    }

    /// <summary>
    /// Replaces or creates the regular file <paramref name="path"/> with <paramref name="content"/>.
    /// </summary>
    /// <param name="path">The file to write. Its parent directory must exist.</param>
    /// <param name="content">The new content, at most <see cref="FileLimits.MaxWriteBytes"/> bytes.</param>
    /// <param name="expectedSha256">The SHA-256 that the current content must have, or <see langword="null"/> if the file must not exist.</param>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Conflict"/> if the current content differs from <paramref name="expectedSha256"/>, <see cref="FileSystemErrorCode.AlreadyExists"/> if the file exists and <paramref name="expectedSha256"/> is <see langword="null"/>, or another code if the path is denied or cannot be written.</exception>
    public WriteResult Write(RelativePath path, byte[] content, string? expectedSha256)
    {
        CheckTarget(path);
        if (content.Length > _limits.MaxWriteBytes)
        {
            throw TooLarge(content.Length);
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current? current = Inspect(parent, path);
            return Replace(parent, path, content, current, expectedSha256);
        }
    }

    /// <summary>
    /// Applies the unified diff <paramref name="patch"/> to the regular text file <paramref name="path"/>, see <see cref="UnifiedPatch"/>.
    /// </summary>
    /// <param name="path">The file to patch, which must exist and be valid UTF-8.</param>
    /// <param name="patch">The diff of the file, at most <see cref="FileLimits.MaxWriteBytes"/> bytes in UTF-8.</param>
    /// <param name="expectedSha256">The SHA-256 that the current content must have, or <see langword="null"/> to rely on the context lines only.</param>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.PatchFailed"/> if the patch does not apply exactly, or another code as for <see cref="Write"/>.</exception>
    public WriteResult Patch(RelativePath path, string patch, string? expectedSha256)
    {
        CheckTarget(path);
        int patchBytes = Encoding.UTF8.GetByteCount(patch);
        if (patchBytes > _limits.MaxWriteBytes)
        {
            throw TooLarge(patchBytes);
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current current = Inspect(parent, path)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{path}' does not exist.");
            if (expectedSha256 is not null && !SameHash(current.Sha256, expectedSha256))
            {
                throw Conflict(path);
            }

            string text;
            try
            {
                text = StrictUtf8.GetString(current.Content);
            }
            catch (DecoderFallbackException)
            {
                throw new FileSystemException(FileSystemErrorCode.PatchFailed, $"'{path}' is not valid UTF-8 text.");
            }

            byte[] result = StrictUtf8.GetBytes(ApplyPatch(text, patch));
            if (result.Length > _limits.MaxFileBytes)
            {
                throw new FileSystemException(FileSystemErrorCode.TooLarge, $"The patched file is {result.Length} bytes, larger than the limit of {_limits.MaxFileBytes} bytes.");
            }

            return Replace(parent, path, result, current, current.Sha256);
        }
    }

    /// <summary>
    /// Creates the directory <paramref name="path"/>.
    /// </summary>
    /// <param name="path">The directory to create.</param>
    /// <param name="parents">Whether missing parent directories are created, and an existing directory is accepted.</param>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.AlreadyExists"/> if the path exists and <paramref name="parents"/> is <see langword="false"/>, or another code if the path is denied or cannot be created.</exception>
    public void CreateDirectory(RelativePath path, bool parents)
    {
        if (path.IsRoot)
        {
            throw new FileSystemException(FileSystemErrorCode.AlreadyExists, "The root already exists.");
        }

        for (RelativePath prefix = path; !prefix.IsRoot; prefix = prefix.Parent)
        {
            _root.DenyList.Check(prefix);
        }

        lock (_root.WriteLock)
        {
            OpenDirectory directory = _root.Open(_native);
            try
            {
                for (int i = 0; i < path.Segments.Count; i++)
                {
                    string name = path.Segments[i];
                    bool last = i == path.Segments.Count - 1;
                    try
                    {
                        directory = _native.Descend(directory, name);
                        if (last && !parents)
                        {
                            throw new FileSystemException(FileSystemErrorCode.AlreadyExists, $"'{path}' already exists.");
                        }

                        continue;
                    }
                    catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.NotFound && (last || parents))
                    {
                    }

                    _native.CreateDirectory(directory, name);
                    _native.Flush(directory.Handle);
                    directory = _native.Descend(directory, name);
                }
            }
            finally
            {
                directory.Dispose();
            }
        }
    }

    /// <summary>
    /// Renames the regular file <paramref name="from"/> to <paramref name="to"/>, which must not exist.
    /// </summary>
    /// <remarks>
    /// Directories are not moved, because moving a directory changes the path of every file below it,
    /// and each of those paths would require a deny list check.
    /// </remarks>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.NotAFile"/> if the source is not a regular file, <see cref="FileSystemErrorCode.AlreadyExists"/> if the destination exists, or another code if a path is denied or cannot be accessed.</exception>
    public WriteResult Move(RelativePath from, RelativePath to)
    {
        CheckTarget(from);
        CheckTarget(to);
        lock (_root.WriteLock)
        {
            using OpenDirectory fromParent = _root.OpenDirectory(_native, from.Parent);
            using OpenDirectory toParent = _root.OpenDirectory(_native, to.Parent);
            Current current = Inspect(fromParent, from)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{from}' does not exist.");
            _native.Rename(fromParent, from.Name, toParent, to.Name, replace: false);
            _native.Flush(toParent.Handle);
            _native.Flush(fromParent.Handle);
            return new WriteResult(to.ToString(), current.Sha256, current.Sha256);
        }
    }

    /// <summary>
    /// Deletes the regular file <paramref name="path"/>. The root must allow deletion.
    /// </summary>
    /// <param name="path">The file to delete.</param>
    /// <param name="expectedSha256">The SHA-256 that the current content must have, or <see langword="null"/> to skip the check.</param>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Denied"/> if the root does not allow deletion or the path is denied, or another code if the path is not a regular file or cannot be deleted.</exception>
    public WriteResult Delete(RelativePath path, string? expectedSha256)
    {
        CheckTarget(path);
        if (!_root.AllowRemove)
        {
            throw new FileSystemException(FileSystemErrorCode.Denied, $"The root '{_root.Name}' does not allow deleting files.");
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current current = Inspect(parent, path)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{path}' does not exist.");
            if (expectedSha256 is not null && !SameHash(current.Sha256, expectedSha256))
            {
                throw Conflict(path);
            }

            _native.DeleteFile(parent, path.Name);
            _native.Flush(parent.Handle);
            return new WriteResult(path.ToString(), current.Sha256, null);
        }
    }

    /// <summary>
    /// Checks <see cref="Write"/> without changing any file, and returns the current and the new content.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown as by <see cref="Write"/>.</exception>
    public WritePlan PlanWrite(RelativePath path, byte[] content, string? expectedSha256)
    {
        CheckTarget(path);
        if (content.Length > _limits.MaxWriteBytes)
        {
            throw TooLarge(content.Length);
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current? current = Inspect(parent, path);
            CheckExpectation(path, current, expectedSha256);
            return new WritePlan(current?.Content, current?.Sha256, content);
        }
    }

    /// <summary>
    /// Checks <see cref="Patch"/> without changing any file, and returns the current and the patched content.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown as by <see cref="Patch"/>.</exception>
    public WritePlan PlanPatch(RelativePath path, string patch, string? expectedSha256)
    {
        CheckTarget(path);
        int patchBytes = Encoding.UTF8.GetByteCount(patch);
        if (patchBytes > _limits.MaxWriteBytes)
        {
            throw TooLarge(patchBytes);
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current current = Inspect(parent, path)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{path}' does not exist.");
            if (expectedSha256 is not null && !SameHash(current.Sha256, expectedSha256))
            {
                throw Conflict(path);
            }

            string text;
            try
            {
                text = StrictUtf8.GetString(current.Content);
            }
            catch (DecoderFallbackException)
            {
                throw new FileSystemException(FileSystemErrorCode.PatchFailed, $"'{path}' is not valid UTF-8 text.");
            }

            return new WritePlan(current.Content, current.Sha256, StrictUtf8.GetBytes(ApplyPatch(text, patch)));
        }
    }

    /// <summary>
    /// Checks <see cref="CreateDirectory"/> against the deny list without changing any file.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Denied"/> if a created path is denied.</exception>
    public void PlanCreateDirectory(RelativePath path)
    {
        if (path.IsRoot)
        {
            throw new FileSystemException(FileSystemErrorCode.AlreadyExists, "The root already exists.");
        }

        for (RelativePath prefix = path; !prefix.IsRoot; prefix = prefix.Parent)
        {
            _root.DenyList.Check(prefix);
        }
    }

    /// <summary>
    /// Checks <see cref="Move"/> without changing any file, and returns the content of the source file.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown as by <see cref="Move"/>.</exception>
    public WritePlan PlanMove(RelativePath from, RelativePath to)
    {
        CheckTarget(from);
        CheckTarget(to);
        lock (_root.WriteLock)
        {
            using OpenDirectory fromParent = _root.OpenDirectory(_native, from.Parent);
            using OpenDirectory toParent = _root.OpenDirectory(_native, to.Parent);
            Current current = Inspect(fromParent, from)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{from}' does not exist.");
            try
            {
                _native.OpenEntry(toParent, to.Name).Dispose();
            }
            catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.NotFound)
            {
                return new WritePlan(current.Content, current.Sha256, current.Content);
            }

            throw new FileSystemException(FileSystemErrorCode.AlreadyExists, $"'{to}' already exists.");
        }
    }

    /// <summary>
    /// Checks <see cref="Delete"/> without changing any file, and returns the content of the file.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown as by <see cref="Delete"/>.</exception>
    public WritePlan PlanDelete(RelativePath path, string? expectedSha256)
    {
        CheckTarget(path);
        if (!_root.AllowRemove)
        {
            throw new FileSystemException(FileSystemErrorCode.Denied, $"The root '{_root.Name}' does not allow deleting files.");
        }

        lock (_root.WriteLock)
        {
            using OpenDirectory parent = _root.OpenDirectory(_native, path.Parent);
            Current current = Inspect(parent, path)
                ?? throw new FileSystemException(FileSystemErrorCode.NotFound, $"'{path}' does not exist.");
            if (expectedSha256 is not null && !SameHash(current.Sha256, expectedSha256))
            {
                throw Conflict(path);
            }

            return new WritePlan(current.Content, current.Sha256, null);
        }
    }

    private void CheckTarget(RelativePath path)
    {
        if (path.IsRoot)
        {
            throw new FileSystemException(FileSystemErrorCode.NotAFile, "The root is a directory.");
        }

        _root.DenyList.Check(path);
    }

    /// <summary>
    /// Returns the content, hash and permissions of the regular file <paramref name="path"/>, or <see langword="null"/> if it does not exist.
    /// </summary>
    private Current? Inspect(OpenDirectory parent, RelativePath path)
    {
        SafeFileHandle handle;
        try
        {
            handle = _native.OpenEntry(parent, path.Name);
        }
        catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.NotFound)
        {
            return null;
        }

        using (handle)
        {
            FileKind kind = _native.KindOf(handle);
            if (kind != FileKind.File)
            {
                throw new FileSystemException(FileSystemErrorCode.NotAFile, kind == FileKind.Directory ? $"'{path}' is a directory." : $"'{path}' is not a regular file.");
            }

            long size = RandomAccess.GetLength(handle);
            if (size > _limits.MaxFileBytes)
            {
                throw new FileSystemException(FileSystemErrorCode.TooLarge, $"'{path}' is {size} bytes, larger than the limit of {_limits.MaxFileBytes} bytes.");
            }

            var content = new byte[size];
            FileContent.ReadExactly(handle, content, 0);
            UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(handle) & PermissionBits;
            return new Current(content, FileContent.Hash(content), mode);
        }
    }

    private static void CheckExpectation(RelativePath path, Current? current, string? expectedSha256)
    {
        if (expectedSha256 is null)
        {
            if (current is not null)
            {
                throw new FileSystemException(FileSystemErrorCode.AlreadyExists, $"'{path}' already exists. Give its SHA-256 to replace it.");
            }
        }
        else if (current is null)
        {
            throw new FileSystemException(FileSystemErrorCode.Conflict, $"'{path}' does not exist, but a SHA-256 of its content was given.");
        }
        else if (!SameHash(current.Sha256, expectedSha256))
        {
            throw Conflict(path);
        }
    }

    private WriteResult Replace(OpenDirectory parent, RelativePath path, byte[] content, Current? current, string? expectedSha256)
    {
        CheckExpectation(path, current, expectedSha256);

        string temporary = TemporaryPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) + TemporarySuffix;
        SafeFileHandle created = _native.CreateExclusive(parent, temporary);
        try
        {
            using (SafeFileHandle handle = created)
            {
                RandomAccess.Write(handle, content, 0);
                if (current?.Mode is UnixFileMode mode && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(handle, mode);
                }

                _native.Flush(handle);
            }

            // The temporary file is closed first, because Windows does not rename a file that is open without delete sharing.
            _native.Rename(parent, temporary, parent, path.Name, replace: expectedSha256 is not null);
        }
        catch
        {
            TryDelete(parent, temporary);
            throw;
        }

        _native.Flush(parent.Handle);
        return new WriteResult(path.ToString(), current?.Sha256, FileContent.Hash(content));
    }

    private void TryDelete(OpenDirectory parent, string name)
    {
        try
        {
            _native.DeleteFile(parent, name);
        }
        catch (FileSystemException)
        {
            // The temporary file was already removed.
        }
    }

    private static bool SameHash(string actual, string expected) => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    private static FileSystemException Conflict(RelativePath path) =>
        new(FileSystemErrorCode.Conflict, $"The content of '{path}' differs from the expected SHA-256.");

    private FileSystemException TooLarge(long size) =>
        new(FileSystemErrorCode.TooLarge, $"The content is {size} bytes, larger than the write limit of {_limits.MaxWriteBytes} bytes.");

    private sealed record Current(byte[] Content, string Sha256, UnixFileMode? Mode);

    /// <summary>
    /// Applies <paramref name="patch"/> to <paramref name="text"/>, see <see cref="UnifiedPatch"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.PatchFailed"/> if the patch is malformed or does not apply exactly.</exception>
    private static string ApplyPatch(string text, string patch)
    {
        try
        {
            return UnifiedPatch.Apply(text, patch);
        }
        catch (PatchException ex)
        {
            throw new FileSystemException(FileSystemErrorCode.PatchFailed, ex.Message);
        }
    }
}

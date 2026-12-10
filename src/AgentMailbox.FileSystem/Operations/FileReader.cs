using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using AgentMailbox.FileSystem.Native;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.FileSystem.Roots;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// Implements the read operations of <c>docs/Design.md</c> section 6.1 on one root.
/// </summary>
/// <remarks>
/// <para>
/// Every path is opened from the root one component at a time without following symbolic links,
/// see <see cref="NativeFiles"/>. A symbolic link is reported by listings, but its target is never
/// read, listed or searched.
/// </para>
/// <para>
/// Recursive listings and searches do not descend into directories named <c>.git</c> below the
/// starting path. A path inside <c>.git</c> can still be given as the starting path.
/// </para>
/// </remarks>
public sealed class FileReader
{
    private const string GitDirectory = ".git";
    private const int BinaryProbeBytes = 8_000;

    private readonly FileRoot _root;
    private readonly FileLimits _limits;
    private readonly NativeFiles _native;

    /// <summary>
    /// Initializes a reader for <paramref name="root"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Unsupported"/> if file operations are not supported on this platform.</exception>
    public FileReader(FileRoot root, FileLimits limits)
        : this(root, limits, NativeFiles.Current)
    {
    }

    internal FileReader(FileRoot root, FileLimits limits, NativeFiles native)
    {
        _root = root;
        _limits = limits;
        _native = native;
    }

    /// <summary>
    /// Returns the metadata of <paramref name="path"/>. A symbolic link is reported with its type only.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown if the path cannot be opened.</exception>
    public FileStatus Stat(RelativePath path)
    {
        if (path.IsRoot)
        {
            using OpenDirectory root = _root.Open(_native);
            return new FileStatus(path.ToString(), FileKind.Directory, null, ModifiedAt(root.Handle), null);
        }

        using OpenDirectory parent = OpenDirectory(path.Parent);
        SafeFileHandle handle;
        try
        {
            handle = _native.OpenEntry(parent, path.Name);
        }
        catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.SymbolicLink)
        {
            return new FileStatus(path.ToString(), FileKind.SymbolicLink, null, null, null);
        }

        using (handle)
        {
            FileKind kind = _native.KindOf(handle);
            return kind switch
            {
                FileKind.File => FileStatusOf(path, handle),
                FileKind.Directory => new FileStatus(path.ToString(), kind, null, ModifiedAt(handle), null),
                _ => new FileStatus(path.ToString(), kind, null, null, null),
            };
        }
    }

    /// <summary>
    /// Lists the directory <paramref name="path"/> to <paramref name="depth"/> levels.
    /// </summary>
    /// <param name="path">The directory to list.</param>
    /// <param name="depth">The number of levels, at least 1. A depth of 1 lists the direct entries only.</param>
    /// <param name="details">Whether to report the size and modification time of each entry, which requires opening it.</param>
    /// <param name="cancellationToken">The token that cancels the listing.</param>
    /// <exception cref="FileSystemException">Thrown if the path is not a directory or cannot be opened.</exception>
    public DirectoryListing List(RelativePath path, int depth = 1, bool details = false, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(depth, 1);
        var entries = new List<DirectoryEntry>();
        var pending = new Stack<(RelativePath Path, int Level)>();
        pending.Push((path, 1));
        bool truncated = false;
        bool first = true;
        while (pending.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (RelativePath directory, int level) = pending.Pop();
            IReadOnlyList<NativeEntry> children;
            OpenDirectory open;
            try
            {
                open = OpenDirectory(directory);
                try
                {
                    children = _native.List(open);
                }
                catch
                {
                    open.Dispose();
                    throw;
                }
            }
            catch (FileSystemException) when (!first)
            {
                // A subdirectory that is not readable, or was removed or replaced during the walk, is omitted.
                continue;
            }

            first = false;
            using (open)
            {
                foreach (NativeEntry child in children.OrderBy(c => c.Name, StringComparer.Ordinal))
                {
                    if (!RelativePath.IsValidName(child.Name))
                    {
                        // A name that the path rules reject cannot be addressed by a later request.
                        continue;
                    }

                    if (entries.Count >= _limits.MaxEntries)
                    {
                        truncated = true;
                        break;
                    }

                    RelativePath childPath = directory.Append(child.Name);
                    entries.Add(details ? Describe(open, childPath, child.Kind) : new DirectoryEntry(childPath.ToString(), child.Kind, null, null));
                    if (child.Kind == FileKind.Directory && level < depth && child.Name != GitDirectory)
                    {
                        pending.Push((childPath, level + 1));
                    }
                }
            }
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new DirectoryListing(entries, truncated);
    }

    /// <summary>
    /// Reads up to <paramref name="length"/> bytes of the regular file <paramref name="path"/> starting at <paramref name="offset"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown if the path is not a regular file, exceeds <see cref="FileLimits.MaxFileBytes"/>, or cannot be opened.</exception>
    public FileChunk Read(RelativePath path, long offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        using SafeFileHandle handle = OpenFile(path);
        long size = CheckedLength(path, handle);
        string sha256 = Hash(handle, size);
        int count = (int)Math.Clamp(size - offset, 0, Math.Min(length, _limits.ChunkBytes));
        var data = new byte[count];
        ReadExactly(handle, data, offset);
        return new FileChunk(data, offset, size, sha256);
    }

    /// <summary>
    /// Reads the lines <paramref name="first"/> to <paramref name="last"/> of the text file <paramref name="path"/>.
    /// </summary>
    /// <param name="path">The file to read.</param>
    /// <param name="first">The one-based number of the first line.</param>
    /// <param name="last">The one-based number of the last line, inclusive, or <see langword="null"/> for the end of the file.</param>
    /// <remarks>
    /// The file is decoded as UTF-8, and invalid bytes are replaced with U+FFFD. Lines end at <c>\n</c>,
    /// and a <c>\r</c> before it is removed.
    /// </remarks>
    /// <exception cref="FileSystemException">Thrown if the path is not a regular file, exceeds <see cref="FileLimits.MaxFileBytes"/>, or cannot be opened.</exception>
    public LineRange ReadLines(RelativePath path, int first, int? last)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(first, 1);
        if (last is int end)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(end, first);
        }

        using SafeFileHandle handle = OpenFile(path);
        long size = CheckedLength(path, handle);
        var content = new byte[size];
        ReadExactly(handle, content, 0);
        string[] lines = SplitLines(Encoding.UTF8.GetString(content));
        var selected = new List<string>();
        long bytes = 0;
        bool truncated = false;
        int stop = Math.Min(last ?? lines.Length, lines.Length);
        for (int i = first; i <= stop; i++)
        {
            string line = lines[i - 1];
            bytes += Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes > _limits.ChunkBytes && selected.Count > 0)
            {
                truncated = true;
                break;
            }

            selected.Add(line);
        }

        return new LineRange(selected, first, lines.Length, Convert.ToHexStringLower(SHA256.HashData(content)), truncated);
    }

    /// <summary>
    /// Searches the file or directory <paramref name="path"/> for lines that match <paramref name="query"/>.
    /// </summary>
    /// <remarks>
    /// Regular expressions run with <see cref="RegexOptions.NonBacktracking"/>, whose matching time is
    /// linear in the input. Binary files, which contain a NUL byte in their first 8000 bytes, and files
    /// larger than <see cref="FileLimits.MaxFileBytes"/> are skipped.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown if the pattern is not a valid regular expression.</exception>
    /// <exception cref="FileSystemException">Thrown if the path cannot be opened.</exception>
    public SearchResult Search(RelativePath path, SearchQuery query, CancellationToken cancellationToken = default)
    {
        Regex regex = CreateRegex(query);
        IEnumerable<RelativePath> files = KindAt(path) switch
        {
            FileKind.File => [path],
            FileKind.Directory => List(path, depth: int.MaxValue, cancellationToken: cancellationToken).Entries
                .Where(entry => entry.Kind == FileKind.File)
                .Select(entry => RelativePath.Parse(entry.Path)),
            _ => throw new FileSystemException(FileSystemErrorCode.NotAFile, $"'{path}' is neither a file nor a directory."),
        };

        var matches = new List<SearchMatch>();
        int searched = 0;
        int skipped = 0;
        long budget = _limits.MaxSearchBytes;
        bool truncated = false;
        foreach (RelativePath file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (query.Include is not null && !query.Include.IsMatch(file))
            {
                continue;
            }

            byte[]? content = TryReadText(file, ref budget, out bool exhausted);
            if (exhausted)
            {
                truncated = true;
                break;
            }

            if (content is null)
            {
                skipped++;
                continue;
            }

            searched++;
            string[] lines = SplitLines(Encoding.UTF8.GetString(content));
            for (int i = 0; i < lines.Length && !truncated; i++)
            {
                if (!regex.IsMatch(lines[i]))
                {
                    continue;
                }

                if (matches.Count >= _limits.MaxMatches)
                {
                    truncated = true;
                    break;
                }

                string text = lines[i].Length > _limits.MaxLineChars ? lines[i][.._limits.MaxLineChars] : lines[i];
                matches.Add(new SearchMatch(file.ToString(), i + 1, text));
            }

            if (truncated)
            {
                break;
            }
        }

        return new SearchResult(matches, searched, skipped, truncated);
    }

    private FileKind KindAt(RelativePath path)
    {
        if (path.IsRoot)
        {
            return FileKind.Directory;
        }

        using OpenDirectory parent = OpenDirectory(path.Parent);
        using SafeFileHandle handle = _native.OpenEntry(parent, path.Name);
        return _native.KindOf(handle);
    }

    private static Regex CreateRegex(SearchQuery query)
    {
        string pattern = query.Literal ? Regex.Escape(query.Pattern) : query.Pattern;
        RegexOptions options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
        if (query.IgnoreCase)
        {
            options |= RegexOptions.IgnoreCase;
        }

        try
        {
            return new Regex(pattern, options);
        }
        catch (NotSupportedException ex)
        {
            // NonBacktracking rejects constructs such as backreferences and lookarounds.
            throw new ArgumentException($"The pattern uses a construct that is not supported: {ex.Message}", nameof(query), ex);
        }
    }

    /// <summary>
    /// Returns the content of a searchable text file, or <see langword="null"/> if the file is skipped.
    /// </summary>
    private byte[]? TryReadText(RelativePath path, ref long budget, out bool exhausted)
    {
        exhausted = false;
        try
        {
            using SafeFileHandle handle = OpenFile(path);
            long size = RandomAccess.GetLength(handle);
            if (size > _limits.MaxFileBytes)
            {
                return null;
            }

            if (size > budget)
            {
                exhausted = true;
                return null;
            }

            budget -= size;
            var content = new byte[size];
            ReadExactly(handle, content, 0);
            return content.AsSpan(0, (int)Math.Min(size, BinaryProbeBytes)).Contains((byte)0) ? null : content;
        }
        catch (FileSystemException)
        {
            return null;
        }
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        string[] lines = text.Split('\n');
        if (text.EndsWith('\n'))
        {
            lines = lines[..^1];
        }

        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].EndsWith('\r'))
            {
                lines[i] = lines[i][..^1];
            }
        }

        return lines;
    }

    /// <summary>
    /// Opens the directory <paramref name="path"/> from the root.
    /// </summary>
    private OpenDirectory OpenDirectory(RelativePath path)
    {
        OpenDirectory directory = _root.Open(_native);
        foreach (string segment in path.Segments)
        {
            try
            {
                directory = _native.Descend(directory, segment);
            }
            catch
            {
                directory.Dispose();
                throw;
            }
        }

        return directory;
    }

    /// <summary>
    /// Opens the regular file <paramref name="path"/> from the root.
    /// </summary>
    private SafeFileHandle OpenFile(RelativePath path)
    {
        if (path.IsRoot)
        {
            throw new FileSystemException(FileSystemErrorCode.NotAFile, "The root is a directory.");
        }

        using OpenDirectory parent = OpenDirectory(path.Parent);
        SafeFileHandle handle = _native.OpenEntry(parent, path.Name);
        FileKind kind;
        try
        {
            kind = _native.KindOf(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        if (kind != FileKind.File)
        {
            handle.Dispose();
            throw kind == FileKind.Directory
                ? new FileSystemException(FileSystemErrorCode.NotAFile, $"'{path}' is a directory.")
                : new FileSystemException(FileSystemErrorCode.NotAFile, $"'{path}' is not a regular file.");
        }

        return handle;
    }

    private DirectoryEntry Describe(OpenDirectory parent, RelativePath path, FileKind kind)
    {
        if (kind is not (FileKind.File or FileKind.Directory))
        {
            return new DirectoryEntry(path.ToString(), kind, null, null);
        }

        try
        {
            using SafeFileHandle handle = _native.OpenEntry(parent, path.Name);
            FileKind actual = _native.KindOf(handle);
            long? size = actual == FileKind.File ? RandomAccess.GetLength(handle) : null;
            return new DirectoryEntry(path.ToString(), actual, size, ModifiedAt(handle));
        }
        catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.SymbolicLink)
        {
            return new DirectoryEntry(path.ToString(), FileKind.SymbolicLink, null, null);
        }
        catch (FileSystemException)
        {
            // An entry that cannot be opened, for example because of permissions, is listed without details.
            return new DirectoryEntry(path.ToString(), kind, null, null);
        }
    }

    private FileStatus FileStatusOf(RelativePath path, SafeFileHandle handle)
    {
        long size = RandomAccess.GetLength(handle);
        string? sha256 = size <= _limits.MaxFileBytes ? Hash(handle, size) : null;
        return new FileStatus(path.ToString(), FileKind.File, size, ModifiedAt(handle), sha256);
    }

    private long CheckedLength(RelativePath path, SafeFileHandle handle)
    {
        long size = RandomAccess.GetLength(handle);
        if (size > _limits.MaxFileBytes)
        {
            throw new FileSystemException(FileSystemErrorCode.TooLarge, $"'{path}' is {size} bytes, larger than the limit of {_limits.MaxFileBytes} bytes.");
        }

        return size;
    }

    private static string Hash(SafeFileHandle handle, long size)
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

    private static void ReadExactly(SafeFileHandle handle, byte[] buffer, long offset)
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

    private static DateTimeOffset ModifiedAt(SafeFileHandle handle) => new(File.GetLastWriteTimeUtc(handle), TimeSpan.Zero);
}

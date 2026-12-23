using System.Globalization;
using ArxCleaner.Core;

namespace ArxCleaner.FileSystem;

/// <summary>An OS file identity. Two names with the same identity are the same file.</summary>
public readonly record struct FileIdentity(ulong Volume, UInt128 File)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Volume:x}:{File:x}");
}

public enum EntryKind { File, Directory, Link, Special }

[Flags]
public enum EntryFlags
{
    None = 0,
    /// <summary>Reading the content would download it.</summary>
    OnlineOnly = 1,
    /// <summary>Managed by a sync client. Deleting it may delete the online copy.</summary>
    CloudManaged = 2,
    /// <summary>Compressed or sparse in a way that makes the reported allocation unreliable.</summary>
    AllocationUnreliable = 4,
    /// <summary>The entry is the root of another mount.</summary>
    MountPoint = 8,
}

/// <summary>Metadata for one directory entry, read without following links and without opening content.</summary>
public readonly record struct FileEntry(
    string Name,
    EntryKind Kind,
    FileIdentity? Identity,
    long LogicalBytes,
    long? AllocatedBytes,
    /// <summary>Null when listing a directory does not reveal it. Ask <see cref="IFileSystemAdapter.Inspect"/>.</summary>
    long? LinkCount,
    DateTimeOffset Modified,
    EntryFlags Flags);

public sealed class FileSystemAccessException(ScanIssueCode code) : Exception(code.ToString())
{
    public ScanIssueCode Code { get; } = code;
}

public sealed class UnsafeRootException(string message) : Exception(message);

public sealed record ScanRoot(string Path, FileIdentity Identity, IReadOnlyList<FileIdentity> Ancestors, Volume Volume);

/// <summary>Reads entries from one open directory. Implementations stream, so a huge directory is not buffered.</summary>
public abstract class DirectoryCursor : IDisposable
{
    /// <summary>Returns false at the end. When <paramref name="issue"/> is set, the entry could not be described.</summary>
    public abstract bool TryRead(out FileEntry entry, out ScanIssue? issue);
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected abstract void Dispose(bool disposing);
}

/// <summary>
/// The only filesystem capability the scanner is given. It has no member that reads content,
/// writes, moves or deletes.
/// </summary>
public interface IFileSystemAdapter
{
    StringComparison NameComparison { get; }

    /// <summary>Turns a user-chosen folder into a canonical root, or throws <see cref="UnsafeRootException"/>.</summary>
    ScanRoot ResolveRoot(string path);

    /// <summary>
    /// Opens a directory without following links and verifies that it is still <paramref name="expected"/>.
    /// Throws <see cref="FileSystemAccessException"/> if it was replaced or cannot be opened.
    /// </summary>
    DirectoryCursor OpenDirectory(string path, FileIdentity expected);

    /// <summary>Reads link count and allocation for one file, without opening its content.</summary>
    FileEntry Inspect(string path, FileIdentity expected);
}

/// <summary>
/// Separate capability for exact duplicate analysis. It is only passed in when the user asks for that
/// analysis, so an ordinary scan cannot read content even by mistake.
/// </summary>
public interface IContentReader
{
    /// <summary>Opens a regular file for reading after verifying identity, without following links.</summary>
    Stream OpenRead(string path, FileIdentity expected);
}

public static class NativeFileSystem
{
    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || IsSupportedMac;

    // The macOS structure layouts used here are the arm64 ones.
    private static bool IsSupportedMac => OperatingSystem.IsMacOS()
        && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

    public static IFileSystemAdapter Create() =>
        OperatingSystem.IsWindows() ? new WindowsFileSystem()
        : OperatingSystem.IsLinux() || IsSupportedMac ? new UnixFileSystem()
        : throw new PlatformNotSupportedException("Scanning is not available on this operating system and processor yet.");
}

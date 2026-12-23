using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ArxCleaner.Core;
using Microsoft.Win32.SafeHandles;

namespace ArxCleaner.FileSystem;

/// <summary>
/// Windows metadata access through directory handles. Files are never opened for data during a scan, and
/// every handle uses FILE_FLAG_OPEN_REPARSE_POINT so links and cloud placeholders are not followed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsFileSystem : IFileSystemAdapter, IContentReader
{
    private const uint AttributeDirectory = 0x10, AttributeSparse = 0x200, AttributeReparse = 0x400, AttributeCompressed = 0x800,
        AttributeOffline = 0x1000, AttributeRecallOnOpen = 0x40000, AttributeRecallOnDataAccess = 0x400000;
    private const uint ReadAttributes = 0x80, ListDirectory = 0x1, ReadData = 0x1, Synchronize = 0x100000;
    private const uint FlagBackupSemantics = 0x02000000, FlagOpenReparsePoint = 0x00200000, FlagOpenNoRecall = 0x00100000, FlagSequential = 0x08000000;

    public StringComparison NameComparison => StringComparison.OrdinalIgnoreCase;

    public ScanRoot ResolveRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0')) throw new UnsafeRootException("Choose a folder to scan.");
        var normalized = path.Trim().Replace('/', '\\');
        if (normalized.StartsWith(@"\\?\", StringComparison.Ordinal) || normalized.StartsWith(@"\\.\", StringComparison.Ordinal) || normalized.StartsWith(@"\??\", StringComparison.Ordinal))
            throw new UnsafeRootException("Device paths are not supported. Use a path such as C:\\Projects.");
        if (normalized.StartsWith(@"\\", StringComparison.Ordinal)) throw new UnsafeRootException("Network folders are not supported yet.");
        var absolute = Path.GetFullPath(normalized);

        FileEntry entry;
        string canonical;
        try
        {
            using var handle = Open(absolute, ReadAttributes, FlagBackupSemantics | FlagOpenReparsePoint);
            entry = Describe(handle, "");
            if (entry.Kind == EntryKind.Link) throw new UnsafeRootException("That is a link. Choose the folder it points to instead.");
            if (entry.Kind != EntryKind.Directory) throw new UnsafeRootException("That is not a folder.");
            canonical = FinalPath(handle);
        }
        catch (FileSystemAccessException e)
        {
            throw new UnsafeRootException(e.Code == ScanIssueCode.Disappeared ? "That folder does not exist." : "That folder cannot be opened, or its drive uses a file system that is not supported yet.");
        }

        if (canonical.Length < 3 || canonical[1] != ':') throw new UnsafeRootException("Only folders on a drive with a letter are supported.");
        var ancestors = new List<FileIdentity>();
        for (var parent = Path.GetDirectoryName(canonical); parent is not null; parent = Path.GetDirectoryName(parent))
        {
            try
            {
                using var handle = Open(parent, ReadAttributes, FlagBackupSemantics | FlagOpenReparsePoint);
                ancestors.Add(Describe(handle, "").Identity!.Value);
            }
            catch (FileSystemAccessException) { break; }
        }

        var identity = entry.Identity!.Value;
        if (ancestors.Count > 0 && ancestors[^1].Volume != identity.Volume)
            throw new UnsafeRootException("That folder is on a drive mounted inside another drive, which is not supported yet.");
        return new ScanRoot(canonical, identity, ancestors, DescribeVolume(canonical, identity.Volume));
    }

    private static Volume DescribeVolume(string canonical, ulong serial)
    {
        var drive = new DriveInfo(canonical[..1]);
        if (drive.DriveType == DriveType.Network) throw new UnsafeRootException("Network folders are not supported yet.");
        string format;
        long? total = null, free = null;
        try
        {
            format = drive.DriveFormat;
            total = drive.TotalSize;
            free = drive.AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { format = "unknown"; }

        var letter = char.ToUpperInvariant(canonical[0]).ToString();
        return new Volume
        {
            Id = letter,
            Key = FormattableString.Invariant($"win:{serial:x}"),
            Label = letter + ":",
            FileSystem = format,
            Kind = drive.DriveType == DriveType.Removable ? VolumeKind.Removable : VolumeKind.Local,
            TotalBytes = total,
            FreeBytes = free,
            // ReFS and Dev Drive can share blocks between files, so only NTFS estimates are offered.
            SupportsEstimates = format.Equals("NTFS", StringComparison.OrdinalIgnoreCase),
        };
    }

    public DirectoryCursor OpenDirectory(string path, FileIdentity expected)
    {
        var handle = Open(path, ListDirectory | ReadAttributes | Synchronize, FlagBackupSemantics | FlagOpenReparsePoint | FlagOpenNoRecall);
        try
        {
            var actual = Describe(handle, "");
            if (actual.Identity != expected || actual.Kind != EntryKind.Directory) throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
            return new Cursor(handle, path, expected.Volume);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public FileEntry Inspect(string path, FileIdentity expected)
    {
        using var handle = Open(path, ReadAttributes, FlagBackupSemantics | FlagOpenReparsePoint | FlagOpenNoRecall);
        var entry = Describe(handle, "");
        return entry.Identity == expected ? entry : throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
    }

    public Stream OpenRead(string path, FileIdentity expected)
    {
        var handle = Open(path, ReadData | ReadAttributes | Synchronize, FlagOpenReparsePoint | FlagOpenNoRecall | FlagSequential);
        try
        {
            var actual = Describe(handle, "");
            if (actual.Identity != expected || actual.Kind != EntryKind.File || (actual.Flags & EntryFlags.OnlineOnly) != 0)
                throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
            return new FileStream(handle, FileAccess.Read, 1);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle Open(string path, uint access, uint flags)
    {
        const uint shareAll = 7, openExisting = 3;
        var extended = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;
        var handle = CreateFile(extended, access, shareAll, 0, openExisting, flags, 0);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw Failure(error);
    }

    private static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[32768];
        fixed (char* pointer = buffer)
        {
            var length = GetFinalPathNameByHandle(handle, pointer, (uint)buffer.Length, 0);
            if (length == 0 || length >= buffer.Length) throw new UnsafeRootException("That folder cannot be opened.");
            var path = new string(pointer, 0, (int)length);
            return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        }
    }

    private static FileEntry Describe(SafeFileHandle handle, string name)
    {
        const int basicInfo = 0, standardInfo = 1, attributeTagInfo = 9, idInfo = 18;
        var basic = stackalloc long[5];
        var standard = stackalloc long[3];
        var tag = stackalloc uint[2];
        var id = stackalloc ulong[3];
        if (!GetFileInformationByHandleEx(handle, basicInfo, basic, 40) ||
            !GetFileInformationByHandleEx(handle, standardInfo, standard, 24) ||
            !GetFileInformationByHandleEx(handle, attributeTagInfo, tag, 8) ||
            !GetFileInformationByHandleEx(handle, idInfo, id, 24))
        {
            throw Failure(Marshal.GetLastPInvokeError());
        }

        var (kind, flags) = Classify(tag[0], tag[1]);
        return new FileEntry(name, kind, new FileIdentity(id[0], new UInt128(id[2], id[1])),
            standard[1], standard[0], *(uint*)(standard + 2), ToTime(basic[2]), flags);
    }

    /// <summary>Decides how to treat an entry from its attributes and reparse tag alone. Public for tests.</summary>
    public static (EntryKind Kind, EntryFlags Flags) Classify(uint attributes, uint reparseTag)
    {
        var flags = EntryFlags.None;
        if ((attributes & (AttributeOffline | AttributeRecallOnOpen | AttributeRecallOnDataAccess)) != 0)
            flags |= EntryFlags.OnlineOnly | EntryFlags.CloudManaged;
        if ((attributes & (AttributeSparse | AttributeCompressed)) != 0) flags |= EntryFlags.AllocationUnreliable;
        var directory = (attributes & AttributeDirectory) != 0;
        if ((attributes & AttributeReparse) != 0)
        {
            const uint cloudMask = 0xFFFF0FFF, cloudTag = 0x9000001A;
            // Any reparse point that is not a known cloud file is treated as a link and left alone.
            if ((reparseTag & cloudMask) != cloudTag) return (EntryKind.Link, flags);
            flags |= EntryFlags.CloudManaged;
        }

        return (directory ? EntryKind.Directory : EntryKind.File, flags);
    }

    private static DateTimeOffset ToTime(long fileTime) =>
        fileTime is <= 0 or > 2650467743999999999 ? DateTimeOffset.MinValue : DateTimeOffset.FromFileTime(fileTime).ToUniversalTime();

    private static FileSystemAccessException Failure(int error) => new(error switch
    {
        2 or 3 => ScanIssueCode.Disappeared,
        5 or 32 or 33 => ScanIssueCode.AccessDenied,
        206 => ScanIssueCode.PathTooLong,
        267 => ScanIssueCode.IdentityChanged,
        _ => ScanIssueCode.IoError,
    });

    private sealed class Cursor(SafeFileHandle handle, string path, ulong volume) : DirectoryCursor
    {
        private const int BufferSize = 64 * 1024;
        private const int IdExtendedDirectoryInfo = 19;
        // FILE_ID_EXTD_DIR_INFO requires 8-byte alignment.
        private readonly ulong[] _buffer = new ulong[BufferSize / sizeof(ulong)];
        private int _next = -1;

        public override bool TryRead(out FileEntry entry, out ScanIssue? issue)
        {
            entry = default;
            issue = null;
            fixed (ulong* start = _buffer)
            {
                while (true)
                {
                    if (_next < 0)
                    {
                        if (!GetFileInformationByHandleEx(handle, IdExtendedDirectoryInfo, start, BufferSize))
                        {
                            const int noMoreFiles = 18;
                            var error = Marshal.GetLastPInvokeError();
                            return error == noMoreFiles ? false : throw Failure(error);
                        }

                        _next = 0;
                    }

                    var record = (byte*)start + _next;
                    var offset = *(int*)record;
                    _next = offset == 0 ? -1 : _next + offset;
                    var name = new string((char*)(record + 88), 0, *(int*)(record + 60) / sizeof(char));
                    if (name is "." or "..") continue;
                    if (!IsWellFormed(name))
                    {
                        issue = new ScanIssue(ScanIssueCode.UnrepresentableName, PathScope.Join(path, name.Replace('\uD800', '?')));
                        return true;
                    }

                    var (kind, flags) = Classify(*(uint*)(record + 56), *(uint*)(record + 68));
                    var identity = new FileIdentity(volume, new UInt128(*(ulong*)(record + 80), *(ulong*)(record + 72)));
                    entry = new FileEntry(name, kind, identity, *(long*)(record + 40), *(long*)(record + 48), null, ToTime(*(long*)(record + 24)), flags);
                    return true;
                }
            }
        }

        private static bool IsWellFormed(string name)
        {
            for (var i = 0; i < name.Length; i++)
            {
                if (!char.IsSurrogate(name[i])) continue;
                if (i + 1 >= name.Length || !char.IsSurrogatePair(name[i], name[i + 1])) return false;
                i++;
            }

            return true;
        }

        protected override void Dispose(bool disposing) => handle.Dispose();
    }

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, void* buffer, uint size);
    [LibraryImport("kernel32", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle handle, char* buffer, uint size, uint flags);
}

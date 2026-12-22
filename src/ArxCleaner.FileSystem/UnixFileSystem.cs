using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Unicode;
using ArxCleaner.Core;
using Microsoft.Win32.SafeHandles;

namespace ArxCleaner.FileSystem;

/// <summary>Linux (statx) and macOS arm64 (fstatat) metadata access. Everything is opened with O_NOFOLLOW.</summary>
[UnsupportedOSPlatform("windows")]
public sealed unsafe partial class UnixFileSystem : IFileSystemAdapter, IContentReader
{
    // Filesystems where st_blocks and link count are enough. Copy-on-write filesystems such as btrfs,
    // xfs with reflink, zfs, bcachefs and APFS are left out because files may share blocks invisibly.
    private static readonly HashSet<string> EstimableFileSystems = new(StringComparer.OrdinalIgnoreCase) { "ext2", "ext3", "ext4", "tmpfs" };
    private static readonly HashSet<string> NetworkFileSystems = new(StringComparer.OrdinalIgnoreCase)
        { "nfs", "nfs4", "cifs", "smb", "smb2", "smb3", "smbfs", "afpfs", "webdav", "fuse.sshfs", "9p", "ceph", "glusterfs" };
    private static readonly HashSet<string> SystemFileSystems = new(StringComparer.OrdinalIgnoreCase)
        { "proc", "sysfs", "devtmpfs", "devfs", "devpts", "cgroup", "cgroup2", "cgroup2fs", "debugfs", "tracefs", "securityfs", "bpf", "configfs", "autofs", "mqueue", "pstore" };

    public StringComparison NameComparison => StringComparison.Ordinal;

    public ScanRoot ResolveRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0')) throw new UnsafeRootException("Choose a folder to scan.");
        var absolute = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        FileEntry entry;
        ulong mount;
        try { entry = Stat(AtCurrentDirectory, absolute, "", out mount); }
        catch (FileSystemAccessException e) when (e.Code == ScanIssueCode.Disappeared) { throw new UnsafeRootException("That folder does not exist."); }
        catch (FileSystemAccessException) { throw new UnsafeRootException("That folder cannot be opened."); }
        if (entry.Kind == EntryKind.Link) throw new UnsafeRootException("That is a link. Choose the folder it points to instead.");
        if (entry.Kind != EntryKind.Directory) throw new UnsafeRootException("That is not a folder.");

        var canonical = RealPath(absolute);
        var check = Stat(AtCurrentDirectory, canonical, "", out _);
        if (check.Identity != entry.Identity) throw new UnsafeRootException("That folder changed while it was being opened. Try again.");

        var ancestors = new List<FileIdentity>();
        for (var parent = Path.GetDirectoryName(canonical); parent is not null; parent = Path.GetDirectoryName(parent))
        {
            try { ancestors.Add(Stat(AtCurrentDirectory, parent, "", out _).Identity!.Value); }
            catch (FileSystemAccessException) { break; }
        }

        return new ScanRoot(canonical, entry.Identity!.Value, ancestors, DescribeVolume(canonical));
    }

    private static Volume DescribeVolume(string canonical)
    {
        // The longest mount point containing the canonical path. This only labels the volume;
        // staying on it is enforced per directory from device and mount ids.
        var drive = DriveInfo.GetDrives()
            .Where(d => PathScope.IsSameOrInside(canonical, d.Name, StringComparison.Ordinal))
            .MaxBy(d => d.Name.Length) ?? new DriveInfo("/");
        string format;
        long? total = null, free = null;
        try
        {
            format = drive.DriveFormat;
            total = drive.TotalSize;
            free = drive.AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { format = "unknown"; }

        if (SystemFileSystems.Contains(format)) throw new UnsafeRootException("That folder belongs to the operating system and holds no cleanable files.");
        if (NetworkFileSystems.Contains(format)) throw new UnsafeRootException("Network folders are not supported yet.");
        return new Volume
        {
            Id = drive.Name,
            Key = "unix:" + drive.Name + ":" + format,
            Label = drive.Name,
            FileSystem = format,
            Kind = VolumeKind.Local,
            TotalBytes = total,
            FreeBytes = free,
            SupportsEstimates = EstimableFileSystems.Contains(format),
        };
    }

    public DirectoryCursor OpenDirectory(string path, FileIdentity expected)
    {
        var fd = Open(path, ODirectory | ONoFollow | OCloseOnExec | ONonBlock);
        if (fd < 0) throw Failure();
        try
        {
            var actual = Stat(fd, "", path, out var mount);
            if (actual.Identity != expected || actual.Kind != EntryKind.Directory) throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
            var stream = FdOpenDir(fd);
            if (stream == 0) throw Failure();
            fd = -1; // Owned by the directory stream from here on.
            return new Cursor(stream, path, expected.Volume, mount);
        }
        finally
        {
            if (fd >= 0) _ = Close(fd);
        }
    }

    public FileEntry Inspect(string path, FileIdentity expected)
    {
        var entry = Stat(AtCurrentDirectory, path, "", out _);
        return entry.Identity == expected ? entry : throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
    }

    public Stream OpenRead(string path, FileIdentity expected)
    {
        var flags = ONoFollow | OCloseOnExec | ONonBlock;
        // O_NOATIME keeps the access time unchanged. It is only allowed for files we own.
        var fd = OperatingSystem.IsLinux() ? Open(path, flags | ONoAccessTime) : -1;
        if (fd < 0) fd = Open(path, flags);
        if (fd < 0) throw Failure();
        var handle = new SafeFileHandle(fd, ownsHandle: true);
        try
        {
            var actual = Stat(fd, "", path, out _);
            if (actual.Identity != expected || actual.Kind != EntryKind.File) throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
            return new FileStream(handle, FileAccess.Read, 1);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static string RealPath(string path)
    {
        var pointer = RealPathNative(path, 0);
        if (pointer == 0) throw new UnsafeRootException("That folder cannot be opened.");
        try { return Marshal.PtrToStringUTF8(pointer)!; }
        finally { Free(pointer); }
    }

    private sealed class Cursor(nint stream, string path, ulong device, ulong mount) : DirectoryCursor
    {
        private nint _stream = stream;
        // d_name follows ino, offset and record length; macOS also stores the name length before the type.
        private static readonly int NameOffset = OperatingSystem.IsMacOS() ? 21 : 19;

        public override bool TryRead(out FileEntry entry, out ScanIssue? issue)
        {
            ObjectDisposedException.ThrowIf(_stream == 0, this);
            entry = default;
            issue = null;
            while (true)
            {
                Marshal.SetLastSystemError(0);
                var record = ReadDir(_stream);
                if (record == 0)
                {
                    if (Marshal.GetLastPInvokeError() == 0) return false;
                    // Stop here: retrying a failing stream could loop forever.
                    throw new FileSystemAccessException(ScanIssueCode.IoError);
                }

                var name = (byte*)record + NameOffset;
                var bytes = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(name);
                if (bytes.SequenceEqual("."u8) || bytes.SequenceEqual(".."u8)) continue;
                if (!Utf8.IsValid(bytes))
                {
                    issue = new ScanIssue(ScanIssueCode.UnrepresentableName, PathScope.Join(path, Encoding.UTF8.GetString(bytes)));
                    return true;
                }

                var text = Encoding.UTF8.GetString(bytes);
                try { entry = StatRaw(DirFd(_stream), name, text, out var entryMount); CheckMount(ref entry, entryMount); }
                catch (FileSystemAccessException e) { issue = new ScanIssue(e.Code, PathScope.Join(path, text)); }
                return true;
            }
        }

        private void CheckMount(ref FileEntry entry, ulong entryMount)
        {
            if (entry.Identity!.Value.Volume != device || entryMount != mount)
                entry = entry with { Flags = entry.Flags | EntryFlags.MountPoint };
        }

        protected override void Dispose(bool disposing)
        {
            if (_stream == 0) return;
            _ = CloseDir(_stream);
            _stream = 0;
        }

        ~Cursor() => Dispose(false);
    }

    private static FileEntry Stat(int directory, string path, string name, out ulong mount)
    {
        var length = Encoding.UTF8.GetByteCount(path);
        var buffer = new byte[length + 1];
        Encoding.UTF8.GetBytes(path, buffer);
        fixed (byte* pointer = buffer) return StatRaw(directory, pointer, name, out mount);
    }

    private static FileEntry StatRaw(int directory, byte* path, string name, out ulong mount)
    {
        // Both kernel structures fit in 256 bytes. Offsets are part of the stable kernel ABI.
        var raw = stackalloc byte[256];
        uint mode;
        FileIdentity identity;
        long size, blocks, links, seconds, nanoseconds;
        var flags = EntryFlags.None;
        if (OperatingSystem.IsMacOS())
        {
            var result = *path == 0 ? FStat(directory, raw) : FStatAt(directory, path, raw, MacNoFollow);
            if (result != 0) throw Failure();
            mode = *(ushort*)(raw + 4);
            links = *(ushort*)(raw + 6);
            identity = new FileIdentity((uint)*(int*)raw, *(ulong*)(raw + 8));
            seconds = *(long*)(raw + 48);
            nanoseconds = *(long*)(raw + 56);
            size = *(long*)(raw + 96);
            blocks = *(long*)(raw + 104);
            const uint compressed = 0x20, dataless = 0x40000000;
            var fileFlags = *(uint*)(raw + 116);
            if ((fileFlags & dataless) != 0) flags |= EntryFlags.OnlineOnly | EntryFlags.CloudManaged;
            if ((fileFlags & compressed) != 0) flags |= EntryFlags.AllocationUnreliable;
            mount = identity.Volume;
        }
        else
        {
            const int noFollow = 0x100, noAutomount = 0x800, emptyPath = 0x1000;
            const uint basicStats = 0x7ff, mountId = 0x1000;
            if (StatX(directory, path, noFollow | noAutomount | emptyPath, basicStats | mountId, raw) != 0) throw Failure();
            var mask = *(uint*)raw;
            if ((mask & basicStats) != basicStats) throw new FileSystemAccessException(ScanIssueCode.IoError);
            const ulong compressedAttribute = 0x4;
            if ((*(ulong*)(raw + 8) & compressedAttribute) != 0) flags |= EntryFlags.AllocationUnreliable;
            links = *(uint*)(raw + 16);
            mode = *(ushort*)(raw + 28);
            var inode = *(ulong*)(raw + 32);
            size = *(long*)(raw + 40);
            blocks = *(long*)(raw + 48);
            seconds = *(long*)(raw + 112);
            nanoseconds = *(uint*)(raw + 120);
            var device = ((ulong)*(uint*)(raw + 136) << 32) | *(uint*)(raw + 140);
            identity = new FileIdentity(device, inode);
            // Older kernels do not report mount ids; the device number still catches ordinary mounts.
            mount = (mask & mountId) != 0 ? *(ulong*)(raw + 144) : device;
        }

        var kind = (mode & 0xF000) switch
        {
            0x8000 => EntryKind.File,
            0x4000 => EntryKind.Directory,
            0xA000 => EntryKind.Link,
            _ => EntryKind.Special,
        };
        return new FileEntry(name, kind, identity, size, blocks * 512, links, ToTime(seconds, nanoseconds), flags);
    }

    private static DateTimeOffset ToTime(long seconds, long nanoseconds)
    {
        const long min = -62135596800, max = 253402300799;
        return DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(seconds, min, max)).AddTicks(seconds is >= min and < max ? nanoseconds / 100 : 0);
    }

    private static FileSystemAccessException Failure() => new(Marshal.GetLastPInvokeError() switch
    {
        1 or 13 => ScanIssueCode.AccessDenied,
        2 => ScanIssueCode.Disappeared,
        // A directory replaced by a file or a link between listing and opening.
        20 => ScanIssueCode.IdentityChanged,
        40 when OperatingSystem.IsLinux() => ScanIssueCode.IdentityChanged,
        62 when OperatingSystem.IsMacOS() => ScanIssueCode.IdentityChanged,
        36 when OperatingSystem.IsLinux() => ScanIssueCode.PathTooLong,
        63 when OperatingSystem.IsMacOS() => ScanIssueCode.PathTooLong,
        _ => ScanIssueCode.IoError,
    });

    private static readonly int AtCurrentDirectory = OperatingSystem.IsMacOS() ? -2 : -100;
    private const int MacNoFollow = 0x20;
    private static readonly bool IsArm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
    private static readonly int ODirectory = OperatingSystem.IsMacOS() ? 0x100000 : IsArm ? 0x4000 : 0x10000;
    private static readonly int ONoFollow = OperatingSystem.IsMacOS() ? 0x100 : IsArm ? 0x8000 : 0x20000;
    private static readonly int OCloseOnExec = OperatingSystem.IsMacOS() ? 0x1000000 : 0x80000;
    private static readonly int ONonBlock = OperatingSystem.IsMacOS() ? 0x4 : 0x800;
    private const int ONoAccessTime = 0x40000;

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);
    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int fd);
    [LibraryImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    private static partial nint FdOpenDir(int fd);
    [LibraryImport("libc", EntryPoint = "dirfd")]
    private static partial int DirFd(nint stream);
    [LibraryImport("libc", EntryPoint = "readdir", SetLastError = true)]
    private static partial nint ReadDir(nint stream);
    [LibraryImport("libc", EntryPoint = "closedir")]
    private static partial int CloseDir(nint stream);
    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static partial int StatX(int directory, byte* path, int flags, uint mask, byte* buffer);
    [LibraryImport("libc", EntryPoint = "fstatat", SetLastError = true)]
    private static partial int FStatAt(int directory, byte* path, byte* buffer, int flags);
    [LibraryImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static partial int FStat(int fd, byte* buffer);
    [LibraryImport("libc", EntryPoint = "realpath", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RealPathNative(string path, nint buffer);
    [LibraryImport("libc", EntryPoint = "free")]
    private static partial void Free(nint pointer);
}

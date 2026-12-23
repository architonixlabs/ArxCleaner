using ArxCleaner.Core;

namespace ArxCleaner.FileSystem;

/// <summary>
/// An in-memory tree of metadata with no content. The demonstration uses it to run the real scanner and
/// rules against large capacities without creating large files, and tests use it to check what is touched.
/// </summary>
public sealed class VirtualFileSystem(StringComparison comparison = StringComparison.OrdinalIgnoreCase) : IFileSystemAdapter
{
    private sealed class Node
    {
        public required string Name;
        public required EntryKind Kind;
        public required FileIdentity Identity;
        public readonly SortedDictionary<string, Node> Children = new(StringComparer.Ordinal);
        public long Logical;
        public long? Allocated;
        public long Links = 1;
        public DateTimeOffset Modified;
        public EntryFlags Flags;
        public ScanIssueCode? Failure;

        public FileEntry Entry => new(Name, Kind, Identity, Logical, Allocated, Links, Modified, Flags);
    }

    private readonly Dictionary<string, (Volume Volume, Node Root)> _volumes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _opened = new(StringComparer.Ordinal);
    private ulong _next = 1;

    public StringComparison NameComparison { get; } = comparison;

    /// <summary>Every directory the scanner opened, for tests.</summary>
    public IReadOnlyCollection<string> Opened => _opened;

    /// <param name="mount">Such as "C:\" or "/".</param>
    public VirtualFileSystem AddVolume(string mount, Volume volume)
    {
        _volumes.Add(mount, (volume, new Node { Name = mount, Kind = EntryKind.Directory, Identity = new FileIdentity((ulong)_volumes.Count + 1, _next++) }));
        return this;
    }

    public FileIdentity AddFile(string path, long bytes, DateTimeOffset modified, long? allocated = null, long links = 1, EntryFlags flags = EntryFlags.None, FileIdentity? identity = null)
    {
        var node = Create(path, EntryKind.File);
        if (identity is not null) node.Identity = identity.Value;
        (node.Logical, node.Allocated, node.Links, node.Modified, node.Flags) = (bytes, allocated ?? bytes, links, modified, flags);
        return node.Identity;
    }

    public void AddDirectory(string path, EntryFlags flags = EntryFlags.None, ScanIssueCode? failure = null)
    {
        var node = Create(path, EntryKind.Directory);
        (node.Flags, node.Failure) = (flags, failure);
    }

    public void AddLink(string path) => Create(path, EntryKind.Link);

    /// <summary>Simulates another program replacing a folder after it was listed.</summary>
    public void Replace(string path) => Find(path)!.Identity = new FileIdentity(Find(path)!.Identity.Volume, _next++);

    private Node Create(string path, EntryKind kind)
    {
        var (_, node, rest) = Locate(path);
        var parts = rest.Split(PathScope.Separator(path), StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (!node.Children.TryGetValue(parts[i], out var child))
            {
                child = new Node { Name = parts[i], Kind = i == parts.Length - 1 ? kind : EntryKind.Directory, Identity = new FileIdentity(node.Identity.Volume, _next++) };
                node.Children.Add(parts[i], child);
            }

            node = child;
        }

        return node;
    }

    private (Volume Volume, Node Root, string Below) Locate(string path)
    {
        var mount = _volumes.Keys.Where(m => path.StartsWith(m, StringComparison.OrdinalIgnoreCase)).MaxBy(m => m.Length)
            ?? throw new UnsafeRootException("That folder does not exist.");
        return (_volumes[mount].Volume, _volumes[mount].Root, path[mount.Length..]);
    }

    private Node? Find(string path)
    {
        var (_, node, rest) = Locate(path);
        foreach (var part in rest.Split(PathScope.Separator(path), StringSplitOptions.RemoveEmptyEntries))
            if (!node.Children.TryGetValue(part, out node!)) return null;
        return node;
    }

    public ScanRoot ResolveRoot(string path)
    {
        var node = Find(path) ?? throw new UnsafeRootException("That folder does not exist.");
        if (node.Kind != EntryKind.Directory) throw new UnsafeRootException("That is not a folder.");
        var (volume, current, rest) = Locate(path);
        var ancestors = new List<FileIdentity>();
        foreach (var part in rest.Split(PathScope.Separator(path), StringSplitOptions.RemoveEmptyEntries))
        {
            ancestors.Add(current.Identity);
            current = current.Children[part];
        }

        return new ScanRoot(path, node.Identity, ancestors, volume);
    }

    public DirectoryCursor OpenDirectory(string path, FileIdentity expected)
    {
        _opened.Add(path);
        var node = Find(path) ?? throw new FileSystemAccessException(ScanIssueCode.Disappeared);
        if (node.Failure is { } failure) throw new FileSystemAccessException(failure);
        if (node.Identity != expected || node.Kind != EntryKind.Directory) throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
        return new Cursor([.. node.Children.Values.Select(c => c.Entry)]);
    }

    public FileEntry Inspect(string path, FileIdentity expected)
    {
        var node = Find(path) ?? throw new FileSystemAccessException(ScanIssueCode.Disappeared);
        return node.Identity == expected ? node.Entry : throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
    }

    private sealed class Cursor(FileEntry[] entries) : DirectoryCursor
    {
        private int _index;

        public override bool TryRead(out FileEntry entry, out ScanIssue? issue)
        {
            issue = null;
            entry = _index < entries.Length ? entries[_index] : default;
            return _index++ < entries.Length;
        }

        protected override void Dispose(bool disposing) { }
    }
}

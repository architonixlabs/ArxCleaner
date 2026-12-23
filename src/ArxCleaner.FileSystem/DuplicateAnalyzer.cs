using System.Security.Cryptography;
using ArxCleaner.Core;

namespace ArxCleaner.FileSystem;

/// <summary>
/// Finds byte-for-byte identical files: same size, then same SHA-256, then a direct comparison.
/// Names for the same physical file are collapsed first. It never suggests which copy to keep.
/// </summary>
internal sealed class DuplicateAnalyzer(IContentReader reader, Func<string, FileIdentity, FileEntry> inspect, long minimumBytes)
{
    private const int MaxCandidates = 200_000;
    private const int BufferSize = 128 * 1024;

    private sealed record Copy(string Path, FileIdentity Identity, long Length, DateTimeOffset Modified, ScanRoot Root);

    private readonly Dictionary<long, List<Copy>> _bySize = [];
    private readonly HashSet<FileIdentity> _seen = [];
    private readonly byte[] _left = new byte[BufferSize];
    private readonly byte[] _right = new byte[BufferSize];

    public bool Truncated { get; private set; }

    public void Add(string path, FileEntry entry, ScanRoot root)
    {
        if (entry.LogicalBytes < Math.Max(1, minimumBytes) || entry.Identity is not { } identity) return;
        if (_seen.Contains(identity)) return;
        if (_seen.Count >= MaxCandidates) { Truncated = true; return; }
        _seen.Add(identity);
        if (!_bySize.TryGetValue(entry.LogicalBytes, out var list)) _bySize[entry.LogicalBytes] = list = [];
        list.Add(new Copy(path, identity, entry.LogicalBytes, entry.Modified, root));
    }

    public void Analyze(Action<Finding> found, Action<ScanIssueCode, string> issue, Action tick, CancellationToken cancellation)
    {
        foreach (var (_, copies) in _bySize.Where(s => s.Value.Count > 1).OrderByDescending(s => s.Key))
        {
            var byHash = new Dictionary<string, List<Copy>>(StringComparer.Ordinal);
            foreach (var copy in copies)
            {
                cancellation.ThrowIfCancellationRequested();
                tick();
                if (Attempt(copy, () => Hash(copy, tick, cancellation), issue) is not { } hash) continue;
                if (!byHash.TryGetValue(hash, out var same)) byHash[hash] = same = [];
                same.Add(copy);
            }

            foreach (var same in byHash.Values.Where(s => s.Count > 1).OrderBy(s => s[0].Path, StringComparer.Ordinal))
            {
                var first = same[0];
                var confirmed = new List<Copy> { first };
                foreach (var other in same.Skip(1))
                    if (Attempt(other, () => Equal(first, other, tick, cancellation) && Unchanged(first) && Unchanged(other) ? "equal" : null, issue) is not null) confirmed.Add(other);
                if (confirmed.Count > 1) found(Describe(confirmed));
            }
        }
    }

    private static string? Attempt(Copy copy, Func<string?> action, Action<ScanIssueCode, string> issue)
    {
        try { return action(); }
        catch (FileSystemAccessException e) { issue(e.Code, copy.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { issue(ScanIssueCode.IoError, copy.Path); }
        return null;
    }

    /// <summary>The bytes were equal while we read them. Report that only if neither file has moved on since it was listed.</summary>
    private bool Unchanged(Copy copy)
    {
        var now = inspect(copy.Path, copy.Identity);
        return now.LogicalBytes == copy.Length && now.Modified == copy.Modified ? true : throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
    }

    private string Hash(Copy copy, Action tick, CancellationToken cancellation)
    {
        using var stream = reader.OpenRead(copy.Path, copy.Identity);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        int read;
        while ((read = stream.Read(_left)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            hash.AppendData(_left.AsSpan(0, read));
            total += read;
            tick();
        }

        // A file that changed length while being read is not the file we listed.
        if (total != copy.Length) throw new FileSystemAccessException(ScanIssueCode.IdentityChanged);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private bool Equal(Copy first, Copy second, Action tick, CancellationToken cancellation)
    {
        using var a = reader.OpenRead(first.Path, first.Identity);
        using var b = reader.OpenRead(second.Path, second.Identity);
        long total = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            tick();
            var left = a.ReadAtLeast(_left, BufferSize, throwOnEndOfStream: false);
            var right = b.ReadAtLeast(_right, BufferSize, throwOnEndOfStream: false);
            if (left != right || !_left.AsSpan(0, left).SequenceEqual(_right.AsSpan(0, right))) return false;
            total += left;
            if (left < BufferSize) return total == first.Length;
        }
    }

    private static Finding Describe(List<Copy> copies)
    {
        var first = copies[0];
        return new Finding
        {
            Id = Scanner.FindingId(FindingCategory.ExactDuplicates, first.Path),
            Category = FindingCategory.ExactDuplicates,
            VolumeId = first.Root.Volume.Id,
            RootPath = first.Root.Path,
            Path = first.Path,
            Disposition = Disposition.ReviewOnly,
            Confidence = Confidence.High,
            Risk = Risk.High,
            Recovery = RecoveryOption.Irreversible,
            Network = NetworkNeed.None,
            FileCount = copies.Count,
            LogicalBytes = copies.Sum(c => c.Length),
            UncertainBytes = copies.Skip(1).Sum(c => c.Length),
            EstimateSource = "Not estimated, because this item is never proposed",
            Evidence = [new Evidence("identicalContent", $"{copies.Count} files of {ByteSize.Format(first.Length)} have exactly the same bytes"),
                .. copies.Select(c => new Evidence("copy", c.Path))],
            Protections = [ExclusionCode.ReviewOnly],
            Reason = $"These {copies.Count} files are identical, byte for byte.",
            Consequence = "Programs may expect each copy to be where it is. ArxCleaner does not choose one for you.",
        };
    }
}

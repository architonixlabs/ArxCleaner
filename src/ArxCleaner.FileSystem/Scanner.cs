using System.Collections.Frozen;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ArxCleaner.Core;

namespace ArxCleaner.FileSystem;

public sealed record ScanOptions
{
    public long LargeFileBytes { get; init; } = 100 * ByteSize.MiB;
    public long OldFileBytes { get; init; } = ByteSize.MiB;
    public int OldFileDays { get; init; } = 365;
    /// <summary>Longest length of the large, old and empty lists. The rest is only counted.</summary>
    public int ListLimit { get; init; } = 1000;
    /// <summary>Issues beyond this number are counted but not listed.</summary>
    public int IssueLimit { get; init; } = 5000;
    /// <summary>Directories never entered, normally ArxCleaner's own data folder.</summary>
    public IReadOnlyCollection<FileIdentity> Excluded { get; init; } = [];
    /// <summary>Set only when the user asked for exact duplicate analysis, which reads file contents.</summary>
    public IContentReader? DuplicateReader { get; init; }
    public long DuplicateMinimumBytes { get; init; } = ByteSize.MiB;
}

public readonly record struct ScanProgress(long Files, long Directories, long LogicalBytes, string Stage);

/// <summary>Receives results in a stable order as they are produced. May block to apply back-pressure.</summary>
public interface IScanSink
{
    void Directory(DirectoryRow row);
    void Finding(Finding finding);
    void Issue(ScanIssue issue);
}

/// <summary>
/// Walks approved roots one directory at a time, depth first, in ordinal name order, with one reader per
/// scan. Memory grows with depth and with the size of the largest single directory's folder list, not
/// with the number of files.
/// </summary>
public sealed class Scanner(IFileSystemAdapter fileSystem, RuleSet rules, TimeProvider clock)
{
    public ScanSession Scan(
        string scanId, ScanSource source, IReadOnlyList<string> roots, ScanOptions options, IScanSink sink,
        IProgress<ScanProgress>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(roots.Count);
        var started = clock.GetUtcNow();
        var resolved = RemoveOverlapping([.. roots.Select(fileSystem.ResolveRoot)]);
        var run = new Run(fileSystem, rules, options, sink, progress, started, cancellation);
        foreach (var root in resolved) run.Walk(root);
        run.Finish();
        return new ScanSession
        {
            Id = scanId,
            StartedAt = started,
            CompletedAt = clock.GetUtcNow(),
            Source = source,
            Roots = [.. resolved.Select(r => r.Path)],
            Volumes = [.. resolved.Select(r => r.Volume).DistinctBy(v => v.Key).OrderBy(v => v.Id, StringComparer.Ordinal)],
            RuleSetVersion = rules.Version,
            Files = run.Files,
            Directories = run.Directories,
            LogicalBytes = run.LogicalBytes,
            AllocatedBytes = run.AllocatedBytes,
            Kinds = run.Kinds,
            Issues = run.IssueCounts,
            TruncatedLists = run.TruncatedLists,
        };
    }

    /// <summary>Drops roots inside other roots, by OS identity, so nothing is counted twice.</summary>
    private static List<ScanRoot> RemoveOverlapping(IReadOnlyList<ScanRoot> roots)
    {
        var distinct = roots.DistinctBy(r => r.Identity).ToList();
        var identities = distinct.Select(r => r.Identity).ToHashSet();
        return [.. distinct.Where(r => !r.Ancestors.Any(identities.Contains)).OrderBy(r => r.Path, StringComparer.Ordinal)];
    }

    private sealed class Frame
    {
        public required long Id;
        public required string Name;
        public required string Path;
        public required FileIdentity Identity;
        public Frame? Parent;
        public int Depth;
        public List<FileEntry> Folders = [];
        public int NextFolder;
        public long Logical, Allocated, Files, Directories;
        public DateTimeOffset? Newest;
        /// <summary>Newest change outside any recognised output folder. This is what "project activity" means.</summary>
        public DateTimeOffset? NewestSource;
        public bool Incomplete, SourceIncomplete, HasSkipped;
        /// <summary>Bit per rule whose project marker is directly inside this folder.</summary>
        public ulong Markers;
        public Candidate? Candidate;
        public Rule? ReviewRule;
        public List<Finding>? Awaiting;
    }

    /// <summary>Totals for one recognised folder. Shared by every frame inside it.</summary>
    private sealed class Candidate(Frame frame, Rule rule, Frame? project)
    {
        public const int MaxShared = 5000;
        public readonly Frame Frame = frame;
        public readonly Rule Rule = rule;
        public readonly Frame? Project = project;
        public readonly Dictionary<FileIdentity, (long Allocated, long Total, long Here)> Shared = [];
        public readonly SortedSet<ExclusionCode> Protections = [];
        public string? InsideEvidence;
        public string? ProtectedEvidence;
        public long Exclusive, Uncertain;
        public bool AllocationKnown = true;
        public bool SharedOverflow;
    }

    private sealed class Run
    {
        private static readonly string EstimateVerified = "Allocated size and link count reported by the file system";
        private readonly IFileSystemAdapter _fs;
        private readonly ScanOptions _options;
        private readonly IScanSink _sink;
        private readonly IProgress<ScanProgress>? _progress;
        private readonly DateTimeOffset _now;
        private readonly CancellationToken _cancellation;
        private readonly IReadOnlyList<Rule> _rules;
        private readonly ILookup<string, (Rule Rule, int Index)> _byLastSegment;
        private readonly FrozenDictionary<string, Rule> _byExtension;
        private readonly HashSet<FileIdentity> _excluded;
        private readonly HashSet<FileIdentity> _linkedSeen = [];
        private readonly TopList _large, _old;
        private readonly Dictionary<ScanIssueCode, long> _issues = [];
        private readonly SortedDictionary<string, (long Files, long Bytes)> _kinds = new(StringComparer.Ordinal);
        private readonly DuplicateAnalyzer? _duplicates;
        private readonly SortedSet<string> _truncated = new(StringComparer.Ordinal);
        private readonly long _progressInterval = Stopwatch.Frequency / 10;
        private long _lastProgress;
        private long _nextId = 1;
        private int _listedIssues, _emptyFolders;
        private ScanRoot _root = null!;

        public Run(IFileSystemAdapter fs, RuleSet rules, ScanOptions options, IScanSink sink, IProgress<ScanProgress>? progress, DateTimeOffset now, CancellationToken cancellation)
        {
            (_fs, _options, _sink, _progress, _now, _cancellation, _rules) = (fs, options, sink, progress, now, cancellation, rules.Rules);
            _byLastSegment = _rules.Select((rule, index) => (rule, index)).Where(r => r.rule.Kind != RuleKind.FileType)
                .ToLookup(r => r.rule.Segments[^1], r => (r.rule, r.index), StringComparer.FromComparison(fs.NameComparison));
            _byExtension = _rules.Where(r => r.Kind == RuleKind.FileType)
                .SelectMany(r => r.Extensions.Select(e => (e, r))).DistinctBy(x => x.e, StringComparer.OrdinalIgnoreCase)
                .ToFrozenDictionary(x => x.e, x => x.r, StringComparer.OrdinalIgnoreCase);
            _excluded = [.. options.Excluded];
            _large = new TopList(options.ListLimit);
            _old = new TopList(options.ListLimit);
            if (options.DuplicateReader is { } reader) _duplicates = new DuplicateAnalyzer(reader, fs.Inspect, options.DuplicateMinimumBytes);
        }

        public long Files, Directories, LogicalBytes, AllocatedBytes;
        public IReadOnlyList<KindTotal> Kinds => [.. _kinds.Select(k => new KindTotal(k.Key, k.Value.Files, k.Value.Bytes)).OrderByDescending(k => k.LogicalBytes).ThenBy(k => k.Kind, StringComparer.Ordinal)];
        public IReadOnlyDictionary<ScanIssueCode, long> IssueCounts => _issues;
        public IReadOnlyList<string> TruncatedLists => [.. _truncated];

        public void Walk(ScanRoot root)
        {
            _root = root;
            if (_excluded.Contains(root.Identity)) { Report(ScanIssueCode.OwnStateSkipped, root.Path); return; }
            var stack = new Stack<Frame>();
            stack.Push(new Frame { Id = _nextId++, Name = root.Path, Path = root.Path, Identity = root.Identity });
            List(stack.Peek());
            while (stack.TryPeek(out var frame))
            {
                _cancellation.ThrowIfCancellationRequested();
                if (frame.NextFolder < frame.Folders.Count)
                {
                    var entry = frame.Folders[frame.NextFolder++];
                    if (Enter(frame, entry) is { } child)
                    {
                        stack.Push(child);
                        List(child);
                    }
                }
                else
                {
                    stack.Pop();
                    Complete(frame);
                }
            }
        }

        private Frame? Enter(Frame parent, FileEntry entry)
        {
            var path = PathScope.Join(parent.Path, entry.Name);
            parent.Directories++;
            if (entry.Identity is not { } identity) { MarkIncomplete(parent, new ScanIssue(ScanIssueCode.IoError, path)); return null; }
            if (_excluded.Contains(identity)) { Skip(parent, ScanIssueCode.OwnStateSkipped, path); return null; }
            if ((entry.Flags & EntryFlags.MountPoint) != 0)
            {
                parent.Candidate?.Protections.Add(ExclusionCode.IncompleteCoverage);
                Skip(parent, ScanIssueCode.MountBoundary, path);
                return null;
            }

            // Listing a placeholder folder could make the sync client fetch its contents.
            if ((entry.Flags & (EntryFlags.OnlineOnly | EntryFlags.CloudManaged)) != 0)
            {
                parent.Candidate?.Protections.Add(ExclusionCode.OnlineOnly);
                Skip(parent, ScanIssueCode.CloudFolderSkipped, path);
                return null;
            }

            var frame = new Frame { Id = _nextId++, Name = entry.Name, Path = path, Identity = identity, Parent = parent, Depth = parent.Depth + 1, Candidate = parent.Candidate };
            if (frame.Candidate is { } outer)
            {
                if (CoreProtections.IsProtectedDirectory(entry.Name)) Protect(outer, "a repository or key folder");
            }
            else
            {
                Recognise(frame);
            }

            return frame;
        }

        /// <summary>Matches a folder against rules using only names already read from its parents.</summary>
        private void Recognise(Frame frame)
        {
            foreach (var (rule, index) in _byLastSegment[frame.Name])
            {
                var ancestor = frame.Parent;
                var matched = true;
                for (var i = rule.Segments.Count - 2; i >= 0 && matched; i--)
                {
                    matched = ancestor is not null && ancestor.Name.Equals(rule.Segments[i], _fs.NameComparison);
                    ancestor = ancestor?.Parent;
                }

                if (!matched) continue;
                if (rule.Kind == RuleKind.KnownDirectory)
                {
                    // A folder named "temp" may hold real projects, so keep looking inside it.
                    if (rule.Disposition == Disposition.ReviewOnly) { frame.ReviewRule = rule; continue; }
                    frame.Candidate = new Candidate(frame, rule, null);
                    return;
                }

                if (ancestor is null || (ancestor.Markers & (1UL << index)) == 0) continue;
                frame.Candidate = new Candidate(frame, rule, ancestor);
                return;
            }
        }

        private void List(Frame frame)
        {
            Directories++;
            try
            {
                using var cursor = _fs.OpenDirectory(frame.Path, frame.Identity);
                while (cursor.TryRead(out var entry, out var issue))
                {
                    _cancellation.ThrowIfCancellationRequested();
                    if (issue is not null) { MarkIncomplete(frame, issue); continue; }
                    var candidate = frame.Candidate;
                    if (candidate is not null && candidate.InsideEvidence is null && candidate.Frame == frame && entry.Kind is EntryKind.File or EntryKind.Directory)
                        candidate.InsideEvidence = candidate.Rule.RequireInside.Any(p => RuleSet.Matches(p, entry.Name, _fs.NameComparison)) ? entry.Name : null;
                    switch (entry.Kind)
                    {
                        case EntryKind.Directory: frame.Folders.Add(entry); break;
                        case EntryKind.File: File(frame, entry); break;
                        case EntryKind.Link: Skip(frame, ScanIssueCode.LinkSkipped, PathScope.Join(frame.Path, entry.Name)); break;
                        default: Skip(frame, ScanIssueCode.SpecialFile, PathScope.Join(frame.Path, entry.Name)); break;
                    }
                }
            }
            catch (FileSystemAccessException e) { MarkIncomplete(frame, new ScanIssue(e.Code, frame.Path)); }

            frame.Folders.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
            Tick("Looking through folders");
        }

        private void File(Frame frame, FileEntry entry)
        {
            Files++;
            frame.Files++;
            if ((Files & 1023) == 0) Tick("Looking through folders");
            for (var i = 0; i < _rules.Count; i++)
            {
                foreach (var marker in _rules[i].ProjectMarkers)
                    if (RuleSet.Matches(marker, entry.Name, _fs.NameComparison)) frame.Markers |= 1UL << i;
            }

            // A file with several names is counted at the first one only.
            var repeated = entry.LinkCount > 1 && entry.Identity is { } linked && !_linkedSeen.Add(linked);
            if (!repeated)
            {
                frame.Logical += entry.LogicalBytes;
                frame.Allocated += entry.AllocatedBytes ?? 0;
                LogicalBytes += entry.LogicalBytes;
                AllocatedBytes += entry.AllocatedBytes ?? 0;
                var kind = FileKinds.Of(entry.Name);
                var total = _kinds.GetValueOrDefault(kind);
                _kinds[kind] = (total.Files + 1, total.Bytes + entry.LogicalBytes);
            }

            frame.Newest = Later(frame.Newest, entry.Modified);
            if (frame.Candidate is { } candidate) { Measure(candidate, frame, entry); return; }
            frame.NewestSource = Later(frame.NewestSource, entry.Modified);
            Notable(frame, entry);
        }

        private void Notable(Frame frame, FileEntry entry)
        {
            var online = (entry.Flags & EntryFlags.OnlineOnly) != 0;
            var tags = FindingTags.None;
            if (entry.LogicalBytes >= _options.LargeFileBytes) tags |= FindingTags.Large;
            if (entry.LogicalBytes >= _options.OldFileBytes && entry.Modified < _now.AddDays(-_options.OldFileDays)) tags |= FindingTags.Old;
            if (!online) _duplicates?.Add(PathScope.Join(frame.Path, entry.Name), entry, _root);
            if (tags == FindingTags.None) return;

            // Build the finding only if it would be kept.
            var list = (tags & FindingTags.Large) != 0 ? _large : _old;
            var path = PathScope.Join(frame.Path, entry.Name);
            if (!list.WouldKeep(entry.LogicalBytes, path)) { _truncated.Add(list == _large ? "large files" : "old files"); return; }
            var rule = _byExtension.GetValueOrDefault(Path.GetExtension(entry.Name));
            var category = online ? FindingCategory.CloudOnlyFile : rule?.Category ?? ((tags & FindingTags.Large) != 0 ? FindingCategory.LargeFile : FindingCategory.OldFile);
            var protections = new List<ExclusionCode>();
            if (online) protections.Add(ExclusionCode.OnlineOnly);
            if (CoreProtections.IsProtectedFile(entry.Name) && rule is null) protections.Add(ExclusionCode.ContainsProtectedData);
            if (rule is null) protections.Add(ExclusionCode.PersonalOrUnknownFile);
            var dropped = list.Add(new Finding
            {
                Id = FindingId(category, path),
                Category = category,
                VolumeId = _root.Volume.Id,
                RootPath = _root.Path,
                Path = path,
                Rule = rule is null ? null : new RuleReference(rule.Id, rule.Version),
                Tags = tags,
                Disposition = rule?.Disposition ?? Disposition.ReviewOnly,
                Confidence = Confidence.Low,
                Risk = Risk.High,
                Recovery = rule?.Recovery ?? RecoveryOption.Irreversible,
                Network = rule?.Network ?? NetworkNeed.None,
                FileCount = 1,
                LogicalBytes = entry.LogicalBytes,
                AllocatedBytes = entry.AllocatedBytes,
                UncertainBytes = online ? 0 : entry.AllocatedBytes ?? 0,
                EstimateSource = "Not estimated, because this item is never proposed",
                LastActivity = entry.Modified,
                Evidence = [new Evidence("size", $"{ByteSize.Format(entry.LogicalBytes)} in one file"), new Evidence("modified", $"Last changed {entry.Modified:yyyy-MM-dd}")],
                Protections = protections,
                Reason = online ? "This file is listed here but its content is stored online." : rule?.Reason ?? "This is a single file that is large or has not changed for a long time.",
                Consequence = online ? "It takes little or no space on this drive." : rule?.Consequence ?? "ArxCleaner does not know what it is for or whether another copy exists.",
            });
            if (dropped) _truncated.Add(list == _large ? "large files" : "old files");
        }

        private void Measure(Candidate candidate, Frame frame, FileEntry entry)
        {
            if (CoreProtections.IsProtectedFile(entry.Name)) Protect(candidate, "a database, key, document, disk image or model file");
            else if (candidate.Rule.ProtectedExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase)) Protect(candidate, "source files");

            if ((entry.Flags & (EntryFlags.OnlineOnly | EntryFlags.CloudManaged)) != 0)
            {
                candidate.Protections.Add(ExclusionCode.OnlineOnly);
                return;
            }

            if (entry.LinkCount is null)
            {
                try { entry = _fs.Inspect(PathScope.Join(frame.Path, entry.Name), entry.Identity!.Value) with { Name = entry.Name }; }
                catch (FileSystemAccessException e)
                {
                    MarkIncomplete(frame, new ScanIssue(e.Code, PathScope.Join(frame.Path, entry.Name)));
                    return;
                }

                // Windows can list an out-of-date time. The file itself has the right one.
                frame.Newest = Later(frame.Newest, entry.Modified);
            }

            if (entry.AllocatedBytes is not { } allocated || (entry.Flags & EntryFlags.AllocationUnreliable) != 0 || !_root.Volume.SupportsEstimates)
            {
                candidate.AllocationKnown = false;
                candidate.Uncertain += entry.AllocatedBytes ?? entry.LogicalBytes;
                return;
            }

            if (entry.LinkCount == 1) { candidate.Exclusive += allocated; return; }
            var identity = entry.Identity!.Value;
            if (candidate.Shared.TryGetValue(identity, out var known))
            {
                // Totals can change under us. Keep the larger count, which can only reduce the estimate.
                candidate.Shared[identity] = (Math.Min(known.Allocated, allocated), Math.Max(known.Total, entry.LinkCount!.Value), known.Here + 1);
            }
            else if (candidate.Shared.Count < Candidate.MaxShared)
            {
                candidate.Shared.Add(identity, (allocated, entry.LinkCount!.Value, 1));
            }
            else
            {
                candidate.SharedOverflow = true;
                candidate.Uncertain += allocated;
            }
        }

        private void Complete(Frame frame)
        {
            _sink.Directory(new DirectoryRow(frame.Id, frame.Parent?.Id ?? 0, frame.Name, frame.Path, frame.Depth,
                frame.Logical, frame.Allocated, frame.Files, frame.Directories, frame.Newest, frame.Incomplete));

            if (frame.Candidate is { } candidate && candidate.Frame == frame)
            {
                var finding = Conclude(candidate);
                if (candidate.Project is { } project) (project.Awaiting ??= []).Add(finding);
                else _sink.Finding(finding);
            }
            else if (frame.Candidate is null)
            {
                if (frame.ReviewRule is { } rule && frame.Files > 0) _sink.Finding(Review(frame, rule));
                if (frame is { Files: 0, Directories: 0, Incomplete: false, HasSkipped: false, Parent: not null }) Empty(frame);
            }

            if (frame.Awaiting is { } awaiting) foreach (var finding in awaiting) _sink.Finding(WithProjectActivity(finding, frame));

            if (frame.Parent is not { } parent) return;
            parent.Logical += frame.Logical;
            parent.Allocated += frame.Allocated;
            parent.Files += frame.Files;
            parent.Directories += frame.Directories;
            parent.Newest = Later(parent.Newest, frame.Newest);
            parent.Incomplete |= frame.Incomplete;
            if (frame.Candidate is not null) return;
            parent.NewestSource = Later(parent.NewestSource, frame.NewestSource);
            parent.SourceIncomplete |= frame.SourceIncomplete;
        }

        private Finding Conclude(Candidate candidate)
        {
            var (frame, rule) = (candidate.Frame, candidate.Rule);
            var remaining = new List<SharedFile>();
            foreach (var (identity, shared) in candidate.Shared.OrderBy(s => s.Key.Volume).ThenBy(s => s.Key.File))
            {
                // Every name is in here, so the data goes when the folder goes.
                if (shared.Here >= shared.Total) candidate.Exclusive += shared.Allocated;
                else remaining.Add(new SharedFile(identity.ToString(), shared.Allocated, shared.Total, shared.Here));
            }

            var evidence = new List<Evidence>();
            if (candidate.Project is { } project)
            {
                var marker = rule.ProjectMarkers.Count == 1 ? rule.ProjectMarkers[0] : "a project file (" + string.Join(", ", rule.ProjectMarkers) + ")";
                evidence.Add(new Evidence("projectMarker", $"{PathScope.Name(project.Path)} contains {marker}"));
            }

            evidence.Add(new Evidence("location", $"The folder is at {rule.RelativePath}"));
            var proven = rule.RequireInside.Count == 0 || candidate.InsideEvidence is not null;
            if (candidate.InsideEvidence is { } inside) evidence.Add(new Evidence("contents", $"It contains {inside}, which the tool creates"));
            else if (!proven) evidence.Add(new Evidence("contents", "It contains nothing that proves which tool created it"));
            if (candidate.ProtectedEvidence is { } found) evidence.Add(new Evidence("protectedContents", $"It contains {found}"));
            if (remaining.Count > 0) evidence.Add(new Evidence("sharedData", $"{remaining.Count} files also have names outside this folder"));
            if (candidate.SharedOverflow) evidence.Add(new Evidence("sharedData", "Too many linked files to track, so the rest count as zero"));

            if (!proven) candidate.Protections.Add(ExclusionCode.OwnershipUncertain);
            if (frame.Incomplete) candidate.Protections.Add(ExclusionCode.IncompleteCoverage);
            return new Finding
            {
                Id = FindingId(rule.Category, frame.Path),
                Category = rule.Category,
                VolumeId = _root.Volume.Id,
                RootPath = _root.Path,
                Path = frame.Path,
                ProjectPath = candidate.Project?.Path,
                Rule = new RuleReference(rule.Id, rule.Version),
                Disposition = rule.Disposition,
                Confidence = proven ? Confidence.High : Confidence.Low,
                Risk = rule.Risk,
                Recovery = rule.Recovery,
                Network = rule.Network,
                FileCount = frame.Files,
                LogicalBytes = frame.Logical,
                AllocatedBytes = candidate.AllocationKnown ? frame.Allocated : null,
                ExclusiveBytes = candidate.Exclusive,
                UncertainBytes = candidate.Uncertain + remaining.Sum(s => s.AllocatedBytes),
                SharedFiles = remaining,
                EstimateSource = _root.Volume.SupportsEstimates ? EstimateVerified : $"Not available on {_root.Volume.FileSystem}, which may share data between files",
                LastActivity = frame.Newest,
                Evidence = evidence,
                Protections = [.. candidate.Protections],
                Reason = rule.Reason,
                Consequence = rule.Consequence,
            };
        }

        private static Finding WithProjectActivity(Finding finding, Frame project)
        {
            // An unreadable part of the project could be the part in use.
            var evidence = project.NewestSource is { } newest
                ? new Evidence("activity", $"The newest file in the project itself changed on {newest:yyyy-MM-dd}")
                : new Evidence("activity", "No dated files were found in the project itself");
            return finding with
            {
                LastActivity = project.NewestSource is null ? null : Later(finding.LastActivity, project.NewestSource),
                Evidence = [.. finding.Evidence, evidence],
                Protections = project.SourceIncomplete ? [.. finding.Protections.Append(ExclusionCode.ActivityUnverifiable).Distinct().Order()] : finding.Protections,
            };
        }

        private Finding Review(Frame frame, Rule rule) => new()
        {
            Id = FindingId(rule.Category, frame.Path),
            Category = rule.Category,
            VolumeId = _root.Volume.Id,
            RootPath = _root.Path,
            Path = frame.Path,
            Rule = new RuleReference(rule.Id, rule.Version),
            Disposition = Disposition.ReviewOnly,
            Confidence = Confidence.Low,
            Risk = rule.Risk,
            Recovery = rule.Recovery,
            Network = rule.Network,
            FileCount = frame.Files,
            LogicalBytes = frame.Logical,
            AllocatedBytes = frame.Allocated,
            UncertainBytes = frame.Allocated,
            EstimateSource = "Not estimated, because this item is never proposed",
            LastActivity = frame.Newest,
            Evidence = [new Evidence("name", $"The folder is named {frame.Name}")],
            Protections = [ExclusionCode.ReviewOnly],
            Reason = rule.Reason,
            Consequence = rule.Consequence,
        };

        private void Empty(Frame frame)
        {
            if (++_emptyFolders > _options.ListLimit) { _truncated.Add("empty folders"); return; }
            _sink.Finding(new Finding
            {
                Id = FindingId(FindingCategory.EmptyFolder, frame.Path),
                Category = FindingCategory.EmptyFolder,
                VolumeId = _root.Volume.Id,
                RootPath = _root.Path,
                Path = frame.Path,
                Disposition = Disposition.ReviewOnly,
                Confidence = Confidence.High,
                Risk = Risk.Low,
                Recovery = RecoveryOption.Irreversible,
                Network = NetworkNeed.None,
                AllocatedBytes = 0,
                EstimateSource = "An empty folder uses no measurable space",
                Evidence = [new Evidence("contents", "The folder has no entries")],
                Protections = [ExclusionCode.ReviewOnly],
                Reason = "This folder is empty.",
                Consequence = "Some programs expect their empty folders to exist. Removing them frees no useful space.",
            });
        }

        public void Finish()
        {
            foreach (var finding in _large.Drain().Concat(_old.Drain())) _sink.Finding(finding);
            if (_duplicates is null) return;
            _duplicates.Analyze(
                finding => _sink.Finding(finding), Report, () => Tick("Comparing possible duplicates"), _cancellation);
            if (_duplicates.Truncated) _truncated.Add("duplicate candidates");
        }

        private static void Protect(Candidate candidate, string what)
        {
            candidate.Protections.Add(ExclusionCode.ContainsProtectedData);
            candidate.ProtectedEvidence ??= what;
        }

        private void Skip(Frame frame, ScanIssueCode code, string path)
        {
            frame.HasSkipped = true;
            Report(code, path);
        }

        private void MarkIncomplete(Frame frame, ScanIssue issue)
        {
            frame.Incomplete = true;
            if (frame.Candidate is null) frame.SourceIncomplete = true;
            Report(issue.Code, issue.Path);
        }

        private void Report(ScanIssueCode code, string path)
        {
            _issues[code] = _issues.GetValueOrDefault(code) + 1;
            // Keep room for real errors: skipped links alone could otherwise fill the list.
            var limit = code.IsError() ? _options.IssueLimit : _options.IssueLimit / 2;
            if (_listedIssues >= limit) { _truncated.Add("issues"); return; }
            _listedIssues++;
            _sink.Issue(new ScanIssue(code, path));
        }

        private void Tick(string stage)
        {
            var now = Stopwatch.GetTimestamp();
            if (_progress is null || now - _lastProgress < _progressInterval) return;
            _lastProgress = now;
            _progress.Report(new ScanProgress(Files, Directories, LogicalBytes, stage));
        }

        private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;
    }

    /// <summary>Stable across scans of the same path. Used locally only and never exported.</summary>
    internal static string FindingId(FindingCategory category, string path) =>
        "f-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{category}\0{path}")).AsSpan(0, 6));

    /// <summary>Keeps the largest N findings, breaking ties by path so the result does not depend on order.</summary>
    private sealed class TopList(int limit)
    {
        private readonly SortedSet<Finding> _items = new(Comparer<Finding>.Create((a, b) =>
            a.LogicalBytes != b.LogicalBytes ? b.LogicalBytes.CompareTo(a.LogicalBytes) : string.CompareOrdinal(a.Path, b.Path)));

        public bool WouldKeep(long bytes, string path) => _items.Count < limit || _items.Max is not { } last
            || bytes > last.LogicalBytes || (bytes == last.LogicalBytes && string.CompareOrdinal(path, last.Path) < 0);

        /// <summary>Returns true if something was dropped to make room.</summary>
        public bool Add(Finding finding)
        {
            _items.Add(finding);
            return _items.Count > limit && _items.Remove(_items.Max!);
        }

        public SortedSet<Finding> Drain() => _items;
    }
}

internal static class FileKinds
{
    private static readonly FrozenDictionary<string, string> Map = new (string Kind, string Extensions)[]
    {
        ("Pictures", ".jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .raw .cr2 .nef .arw .svg .psd"),
        ("Video", ".mp4 .mkv .mov .avi .wmv .webm .m4v .mpg .mpeg"),
        ("Audio", ".mp3 .wav .flac .aac .m4a .ogg .opus .wma"),
        ("Documents", ".pdf .doc .docx .xls .xlsx .ppt .pptx .odt .ods .odp .txt .md .rtf .epub .csv"),
        ("Archives and installers", ".zip .7z .rar .tar .gz .xz .bz2 .zst .msi .msix .iso .dmg .pkg .deb .rpm .nupkg .cab"),
        ("Programs and libraries", ".exe .dll .so .dylib .pdb .lib .a .o .obj .sys .node .wasm"),
        ("Source code", ".cs .ts .tsx .js .jsx .mjs .cjs .py .java .kt .go .rs .c .h .cpp .hpp .html .css .scss .json .xml .yml .yaml .sh .ps1 .sql"),
        ("AI models", ".gguf .ggml .safetensors .ckpt .pt .pth .onnx .h5"),
        ("Databases and disk images", ".db .sqlite .sqlite3 .mdf .ldf .vhd .vhdx .vmdk .vdi .qcow2"),
    }.SelectMany(k => k.Extensions.Split(' ').Select(e => (e, k.Kind))).ToFrozenDictionary(x => x.e, x => x.Kind, StringComparer.OrdinalIgnoreCase);

    public static string Of(string name) => Map.GetValueOrDefault(Path.GetExtension(name), "Other");
}

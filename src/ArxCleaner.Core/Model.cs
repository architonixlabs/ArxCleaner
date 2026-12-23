namespace ArxCleaner.Core;

public enum FindingCategory
{
    DotNetBuildOutput,
    AngularCache,
    NodeDependencies,
    PackageCache,
    LocalModel,
    TemporaryData,
    CloudOnlyFile,
    LargeFile,
    OldFile,
    EmptyFolder,
    ExactDuplicates,
}

/// <summary>How sure we are about what an item is. This says nothing about whether it is disposable.</summary>
public enum Confidence { Low, Medium, High }

/// <summary>How bad it would be to lose the item if the identification is correct.</summary>
public enum Risk { Low, Medium, High }

public enum RecoveryOption
{
    /// <summary>Losing it cannot be undone by any known process.</summary>
    Irreversible,
    /// <summary>A tool can produce an equivalent again. A rebuild is not an undo.</summary>
    Rebuildable,
    /// <summary>It can probably be downloaded again.</summary>
    Redownloadable,
}

public enum NetworkNeed { None, Possible, Required }

/// <summary>What a rule permits. Only <see cref="Eligible"/> items can ever reach a proposal.</summary>
public enum Disposition { Eligible, ReviewOnly, Protected }

[Flags]
public enum FindingTags { None = 0, Large = 1, Old = 2 }

public enum ExclusionCode
{
    // Facts established by the scan. They cannot be relaxed by policy.
    ReviewOnly,
    PersonalOrUnknownFile,
    ProtectedCategory,
    ContainsProtectedData,
    OwnershipUncertain,
    OnlineOnly,
    IncompleteCoverage,
    ActivityUnverifiable,
    UnsupportedVolume,

    // Decided when a plan is evaluated.
    Pinned,
    RecentActivity,
    NeededOffline,
    OtherVolume,
    OverlapsAnotherItem,
    SharedOutsideSelection,
    SpaceUnknown,
}

public sealed record Evidence(string Code, string Detail);

public sealed record RuleReference(string Id, string Version);

/// <summary>A file with several names, not all of which were accounted for inside one finding.</summary>
public sealed record SharedFile(string Identity, long AllocatedBytes, long TotalLinks, long LinksHere);

/// <summary>
/// Facts recorded by a scan. Eligibility is deliberately not stored here: it is derived from
/// these facts, the current pins and the current policy each time a plan is made.
/// </summary>
public sealed record Finding
{
    public required string Id { get; init; }
    public required FindingCategory Category { get; init; }
    public required string VolumeId { get; init; }
    public required string RootPath { get; init; }
    public required string Path { get; init; }
    public string? ProjectPath { get; init; }
    public RuleReference? Rule { get; init; }
    public FindingTags Tags { get; init; }
    public required Disposition Disposition { get; init; }
    public required Confidence Confidence { get; init; }
    public required Risk Risk { get; init; }
    public required RecoveryOption Recovery { get; init; }
    public required NetworkNeed Network { get; init; }

    public long FileCount { get; init; }
    public long LogicalBytes { get; init; }
    /// <summary>Null when at least one file's allocation could not be determined.</summary>
    public long? AllocatedBytes { get; init; }
    /// <summary>Allocated bytes whose every name lies inside this finding, on a volume where that is meaningful.</summary>
    public long ExclusiveBytes { get; init; }
    /// <summary>Bytes that might or might not be released. Contributes zero to every estimate.</summary>
    public long UncertainBytes { get; init; }
    public IReadOnlyList<SharedFile> SharedFiles { get; init; } = [];
    public required string EstimateSource { get; init; }

    /// <summary>Newest file change seen in the owning project and in the item itself. Null if none was observed.</summary>
    public DateTimeOffset? LastActivity { get; init; }
    public IReadOnlyList<Evidence> Evidence { get; init; } = [];
    public IReadOnlyList<ExclusionCode> Protections { get; init; } = [];
    public required string Reason { get; init; }
    public required string Consequence { get; init; }
}

public enum VolumeKind { Local, Removable, Network, Virtual }

public sealed record Volume
{
    /// <summary>Short identifier used on the command line, such as "C".</summary>
    public required string Id { get; init; }
    /// <summary>Stable local key that pins are stored against. Never exported.</summary>
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string FileSystem { get; init; }
    public required VolumeKind Kind { get; init; }
    public long? TotalBytes { get; init; }
    public long? FreeBytes { get; init; }
    /// <summary>
    /// True only for filesystems where link count and allocation are enough to predict released space.
    /// Volumes that may share blocks between files (clones, reflinks) are false.
    /// </summary>
    public required bool SupportsEstimates { get; init; }
}

public enum ScanSource { Local, Demo }

public sealed record KindTotal(string Kind, long Files, long LogicalBytes);

public sealed record ScanSession
{
    public required string Id { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required DateTimeOffset CompletedAt { get; init; }
    public required ScanSource Source { get; init; }
    public required IReadOnlyList<string> Roots { get; init; }
    public required IReadOnlyList<Volume> Volumes { get; init; }
    public required string RuleSetVersion { get; init; }
    public long Files { get; init; }
    public long Directories { get; init; }
    public long LogicalBytes { get; init; }
    public long AllocatedBytes { get; init; }
    public IReadOnlyList<KindTotal> Kinds { get; init; } = [];
    public IReadOnlyDictionary<ScanIssueCode, long> Issues { get; init; } = new Dictionary<ScanIssueCode, long>();
    /// <summary>Names of lists that were cut to their largest entries.</summary>
    public IReadOnlyList<string> TruncatedLists { get; init; } = [];

    public bool IsComplete => !Issues.Keys.Any(k => k.IsError());
}

public enum ScanIssueCode
{
    // Deliberately not followed. Coverage of the chosen scope is still complete.
    LinkSkipped,
    MountBoundary,
    CloudFolderSkipped,
    SpecialFile,
    OwnStateSkipped,

    // Something in scope could not be examined.
    AccessDenied,
    Disappeared,
    IdentityChanged,
    UnrepresentableName,
    PathTooLong,
    IoError,
}

public static class ScanIssueCodes
{
    public static bool IsError(this ScanIssueCode code) => code >= ScanIssueCode.AccessDenied;
}

public sealed record ScanIssue(ScanIssueCode Code, string Path);

public sealed record DirectoryRow(
    long Id, long ParentId, string Name, string Path, int Depth,
    long LogicalBytes, long AllocatedBytes, long Files, long Directories,
    DateTimeOffset? Newest, bool Incomplete);

/// <summary>A user decision to keep a path. Applies to everything inside it and anything containing it.</summary>
public sealed record Pin(string VolumeKey, string Path, DateTimeOffset CreatedAt);

public sealed record Policy
{
    public const int DefaultRecentDays = 30;

    /// <summary>Projects changed within this many days are protected.</summary>
    public int RecentDays { get; init; } = DefaultRecentDays;
    /// <summary>When set, anything that might need the network to come back is excluded.</summary>
    public bool Offline { get; init; }
}

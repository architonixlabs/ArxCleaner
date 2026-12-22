using System.Text.Json.Serialization;

namespace ArxCleaner.Core;

public enum PlanStrategy { LowestDisruption, LeastRedownload, FewestActions }

public enum GoalKind
{
    /// <summary>Free this many bytes on top of what is free now.</summary>
    FreeAdditional,
    /// <summary>End with at least this many bytes free.</summary>
    ReachFree,
}

public sealed record Goal(GoalKind Kind, long Bytes);

public sealed record PlanRequest
{
    public required string VolumeId { get; init; }
    public required Goal Goal { get; init; }
    public Policy Policy { get; init; } = new();
}

/// <summary>One indivisible action: usually one finding, or several that hold the only names of the same data.</summary>
public sealed record PlanItem
{
    public required string Id { get; init; }
    public required IReadOnlyList<string> FindingIds { get; init; }
    public required IReadOnlyList<string> Paths { get; init; }
    public required FindingCategory Category { get; init; }
    public required long PotentialBytes { get; init; }
    public required Risk Risk { get; init; }
    public required NetworkNeed Network { get; init; }
    public required RecoveryOption Recovery { get; init; }
    public required string EstimateSource { get; init; }
}

public sealed record Proposal
{
    public required PlanStrategy Strategy { get; init; }
    public required IReadOnlyList<PlanItem> Items { get; init; }
    /// <summary>Space that might be released if every item were permanently disposed of.</summary>
    public required long PotentialBytes { get; init; }
    public required long ShortfallBytes { get; init; }
    public bool ReachesGoal => ShortfallBytes == 0;
}

public sealed record ExcludedFinding(string FindingId, string Path, FindingCategory Category, long LogicalBytes, IReadOnlyList<Exclusion> Reasons);

public sealed record Plan
{
    public required string ScanId { get; init; }
    public required Volume Volume { get; init; }
    public required Goal Goal { get; init; }
    public required Policy Policy { get; init; }
    /// <summary>Additional bytes needed once existing free space is taken into account.</summary>
    public required long RequiredBytes { get; init; }
    public required IReadOnlyList<Proposal> Proposals { get; init; }
    /// <summary>Everything eligible on this volume, whether or not a proposal needed it.</summary>
    public required IReadOnlyList<PlanItem> Eligible { get; init; }
    public required IReadOnlyList<ExcludedFinding> Excluded { get; init; }

    // This build has no component capable of changing the disk, so these are constants rather than estimates.
    public long ActuallyFreedBytes { get; }
    public long SameVolumeStagingReleasesBytes { get; }
    public bool IsSimulation { get; } = true;

    [JsonIgnore]
    public long EligibleBytes => Eligible.Sum(i => i.PotentialBytes);

    public Proposal For(PlanStrategy strategy) => Proposals.Single(p => p.Strategy == strategy);
}

/// <summary>
/// Goal-based selection. A transparent greedy pass by tier, then a pruning pass. It is deterministic
/// and runs in O(n log n), and does not promise the mathematically smallest selection.
/// See docs/adr/0003-planner-heuristic.md.
/// </summary>
public static class Planner
{
    public static Plan Create(ScanSession scan, IReadOnlyList<Finding> findings, IReadOnlyCollection<Pin> pins, PlanRequest request)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Goal.Bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(request.Policy.RecentDays);
        var volumes = scan.Volumes.ToDictionary(v => v.Id, StringComparer.Ordinal);
        if (!volumes.TryGetValue(request.VolumeId, out var target))
            throw new ArgumentException("The requested volume was not part of this scan.", nameof(request));

        var required = request.Goal.Kind == GoalKind.FreeAdditional
            ? request.Goal.Bytes
            : Math.Max(0, request.Goal.Bytes - (target.FreeBytes
                ?? throw new InvalidOperationException("Free space on this volume is unknown, so a final free-space goal cannot be planned.")));

        var excluded = new List<ExcludedFinding>();
        var eligible = new List<Finding>();
        void Exclude(Finding finding, IEnumerable<ExclusionCode> codes) => excluded.Add(new ExcludedFinding(
            finding.Id, finding.Path, finding.Category, finding.LogicalBytes,
            [.. codes.Select(c => Exclusions.Describe(c, finding, request.Policy, scan.StartedAt))]));

        foreach (var finding in findings)
        {
            var codes = Eligibility.Evaluate(finding, volumes[finding.VolumeId], request.Policy, pins, scan.StartedAt);
            if (finding.VolumeId != target.Id) codes = [.. codes, ExclusionCode.OtherVolume];
            if (codes.Count == 0) eligible.Add(finding); else Exclude(finding, codes);
        }

        var independent = RemoveNested(eligible, f => Exclude(f, [ExclusionCode.OverlapsAnotherItem]));
        var items = Group(independent, f => Exclude(f, [f.SharedFiles.Count > 0 ? ExclusionCode.SharedOutsideSelection : ExclusionCode.SpaceUnknown]));

        return new Plan
        {
            ScanId = scan.Id,
            Volume = target,
            Goal = request.Goal,
            Policy = request.Policy,
            RequiredBytes = required,
            Proposals = [.. Enum.GetValues<PlanStrategy>().Select(s => Propose(items, required, s))],
            Eligible = items,
            Excluded = [.. excluded.OrderByDescending(e => e.LogicalBytes).ThenBy(e => e.Path, StringComparer.Ordinal).ThenBy(e => e.FindingId, StringComparer.Ordinal)],
        };
    }

    private static List<Finding> RemoveNested(List<Finding> findings, Action<Finding> onNested)
    {
        var kept = new List<Finding>();
        var keptPaths = new HashSet<string>(StringComparer.Ordinal);
        // Parents have shorter paths, so they are always decided before anything inside them.
        foreach (var finding in findings.OrderBy(f => f.Path.Length).ThenBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Id, StringComparer.Ordinal))
        {
            if (HasKeptAncestor(finding.Path)) { onNested(finding); continue; }
            keptPaths.Add(finding.Path);
            kept.Add(finding);
        }

        return kept;

        bool HasKeptAncestor(string path)
        {
            var separator = PathScope.Separator(path);
            if (keptPaths.Contains(path)) return true;
            for (var i = path.LastIndexOf(separator); i > 0; i = path.LastIndexOf(separator, i - 1))
                if (keptPaths.Contains(path[..i])) return true;
            return false;
        }
    }

    /// <summary>
    /// Joins findings that together hold every name of a file. Data with a name anywhere else counts as zero.
    /// </summary>
    private static List<PlanItem> Group(List<Finding> findings, Action<Finding> onWorthless)
    {
        var parent = Enumerable.Range(0, findings.Count).ToArray();
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        var accounted = findings
            .SelectMany((f, index) => f.SharedFiles.Select(s => (Index: index, File: s)))
            .GroupBy(x => x.File.Identity, StringComparer.Ordinal)
            .Where(g => g.Sum(x => x.File.LinksHere) == g.First().File.TotalLinks)
            .Select(g => (Members: g.Select(x => x.Index).ToArray(), Bytes: g.Min(x => x.File.AllocatedBytes)))
            .ToList();
        foreach (var (members, _) in accounted)
            foreach (var member in members) parent[Find(member)] = Find(members[0]);

        var sharedBytes = new long[findings.Count];
        foreach (var (members, bytes) in accounted) sharedBytes[Find(members[0])] += bytes;

        var items = new List<PlanItem>();
        foreach (var group in Enumerable.Range(0, findings.Count).GroupBy(Find))
        {
            var members = group.Select(i => findings[i]).OrderBy(f => f.Id, StringComparer.Ordinal).ToList();
            var bytes = members.Sum(f => f.ExclusiveBytes) + sharedBytes[group.Key];
            if (bytes <= 0)
            {
                members.ForEach(onWorthless);
                continue;
            }

            items.Add(new PlanItem
            {
                Id = members[0].Id,
                FindingIds = [.. members.Select(f => f.Id)],
                Paths = [.. members.Select(f => f.Path)],
                Category = members[0].Category,
                PotentialBytes = bytes,
                Risk = members.Max(f => f.Risk),
                Network = members.Max(f => f.Network),
                Recovery = members.Min(f => f.Recovery),
                EstimateSource = string.Join("; ", members.Select(f => f.EstimateSource).Distinct()),
            });
        }

        return [.. items.OrderByDescending(i => i.PotentialBytes).ThenBy(i => i.Id, StringComparer.Ordinal)];
    }

    private static Proposal Propose(List<PlanItem> items, long required, PlanStrategy strategy)
    {
        var chosen = new List<PlanItem>();
        var total = 0L;
        foreach (var tier in items.GroupBy(i => Tier(i, strategy)).OrderBy(g => g.Key))
        {
            if (total >= required) break;
            // Largest first until one item can finish the job, then the smallest item that does.
            var ordered = tier.OrderByDescending(i => i.PotentialBytes).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
            for (var i = 0; i < ordered.Count && total < required; i++)
            {
                var gap = required - total;
                var pick = ordered[i];
                if (pick.PotentialBytes >= gap)
                    pick = ordered.Skip(i).TakeWhile(x => x.PotentialBytes >= gap).MinBy(x => (x.PotentialBytes, x.Id), ByBytesThenId)!;
                chosen.Add(pick);
                total += pick.PotentialBytes;
            }
        }

        // Later picks may have made earlier ones unnecessary. Drop the most disruptive first.
        for (var i = chosen.Count - 1; i >= 0; i--)
        {
            if (total - chosen[i].PotentialBytes < required) continue;
            total -= chosen[i].PotentialBytes;
            chosen.RemoveAt(i);
        }

        return new Proposal
        {
            Strategy = strategy,
            Items = [.. chosen.OrderByDescending(i => i.PotentialBytes).ThenBy(i => i.Id, StringComparer.Ordinal)],
            PotentialBytes = total,
            ShortfallBytes = Math.Max(0, required - total),
        };
    }

    private static readonly Comparer<(long Bytes, string Id)> ByBytesThenId = Comparer<(long Bytes, string Id)>.Create(
        (a, b) => a.Bytes != b.Bytes ? a.Bytes.CompareTo(b.Bytes) : string.CompareOrdinal(a.Id, b.Id));

    private static (long, long) Tier(PlanItem item, PlanStrategy strategy) => strategy switch
    {
        PlanStrategy.LowestDisruption => ((long)item.Risk, (long)item.Network),
        // Size on disk stands in for download size, which is not known. Ordering uses it, no claim is made from it.
        PlanStrategy.LeastRedownload => (item.Network == NetworkNeed.None ? 0 : item.PotentialBytes, (long)item.Risk),
        PlanStrategy.FewestActions => (0, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(strategy)),
    };
}

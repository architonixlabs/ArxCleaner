namespace ArxCleaner.Core;

public sealed record CategoryChange(FindingCategory Category, long BeforeCount, long AfterCount, long BeforeBytes, long AfterBytes)
{
    public long DeltaBytes => AfterBytes - BeforeBytes;
}

public sealed record VolumeChange(string VolumeId, long? BeforeFreeBytes, long? AfterFreeBytes)
{
    public long? DeltaBytes => AfterFreeBytes - BeforeFreeBytes;
}

public sealed record ScanComparison
{
    public required string BeforeId { get; init; }
    public required string AfterId { get; init; }
    /// <summary>Reasons the numbers cannot be read as like for like. Empty means comparable.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }
    public required IReadOnlyList<CategoryChange> Categories { get; init; }
    public required IReadOnlyList<VolumeChange> Volumes { get; init; }
    public required long LogicalDeltaBytes { get; init; }
    public required long FilesDelta { get; init; }
    public bool IsComparable => Warnings.Count == 0;
    public string Attribution { get; } = "Free space also changes because of other programs. This comparison does not show what caused a change.";
}

public static class Comparer
{
    public static ScanComparison Compare(ScanSession before, IReadOnlyList<Finding> beforeFindings, ScanSession after, IReadOnlyList<Finding> afterFindings)
    {
        var warnings = new List<string>();
        if (!before.Roots.Order(StringComparer.Ordinal).SequenceEqual(after.Roots.Order(StringComparer.Ordinal)))
            warnings.Add("The scans cover different folders.");
        if (!before.Volumes.Select(v => v.Key).Order(StringComparer.Ordinal).SequenceEqual(after.Volumes.Select(v => v.Key).Order(StringComparer.Ordinal)))
            warnings.Add("The scans cover different drives.");
        if (before.RuleSetVersion != after.RuleSetVersion) warnings.Add("The scans used different rule versions.");
        if (!before.IsComplete || !after.IsComplete) warnings.Add("At least one scan could not examine everything in its scope.");
        if (before.StartedAt > after.StartedAt) warnings.Add("The “before” scan is newer than the “after” scan.");

        var b = Totals(beforeFindings);
        var a = Totals(afterFindings);
        return new ScanComparison
        {
            BeforeId = before.Id,
            AfterId = after.Id,
            Warnings = warnings,
            Categories = [.. Enum.GetValues<FindingCategory>()
                .Where(c => b.ContainsKey(c) || a.ContainsKey(c))
                .Select(c => new CategoryChange(c, b.GetValueOrDefault(c).Count, a.GetValueOrDefault(c).Count, b.GetValueOrDefault(c).Bytes, a.GetValueOrDefault(c).Bytes))],
            Volumes = [.. before.Volumes.Join(after.Volumes, v => v.Key, v => v.Key, (x, y) => new VolumeChange(x.Id, x.FreeBytes, y.FreeBytes))],
            LogicalDeltaBytes = after.LogicalBytes - before.LogicalBytes,
            FilesDelta = after.Files - before.Files,
        };
    }

    private static Dictionary<FindingCategory, (long Count, long Bytes)> Totals(IReadOnlyList<Finding> findings) =>
        findings.GroupBy(f => f.Category).ToDictionary(g => g.Key, g => ((long)g.Count(), g.Sum(f => f.LogicalBytes)));
}

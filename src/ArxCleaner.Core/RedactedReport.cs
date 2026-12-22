using System.Runtime.InteropServices;

namespace ArxCleaner.Core;

/// <summary>
/// A report that is safe to share. It is built up from an explicit list of aggregate fields instead of
/// stripping a full scan, so a new field on a finding cannot leak by default.
/// </summary>
public sealed record RedactedReport
{
    public required string ScanDate { get; init; }
    public required string Source { get; init; }
    public required string OperatingSystem { get; init; }
    public required string Architecture { get; init; }
    public required string RuleSetVersion { get; init; }
    public required bool CoverageComplete { get; init; }
    public required int RootCount { get; init; }
    public required long Files { get; init; }
    public required long Directories { get; init; }
    public required long LogicalBytes { get; init; }
    public required IReadOnlyList<RedactedVolume> Volumes { get; init; }
    public required IReadOnlyList<RedactedCategory> Categories { get; init; }
    public required IReadOnlyDictionary<string, long> Issues { get; init; }

    public static RedactedReport Create(ScanSession scan, IReadOnlyList<Finding> findings, IReadOnlyCollection<Pin> pins, Policy policy)
    {
        var volumes = scan.Volumes.ToDictionary(v => v.Id, StringComparer.Ordinal);
        return new RedactedReport
        {
            ScanDate = scan.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Source = scan.Source.ToString(),
            OperatingSystem = System.OperatingSystem.IsWindows() ? "windows" : System.OperatingSystem.IsMacOS() ? "macos" : System.OperatingSystem.IsLinux() ? "linux" : "other",
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            RuleSetVersion = scan.RuleSetVersion,
            CoverageComplete = scan.IsComplete,
            RootCount = scan.Roots.Count,
            Files = scan.Files,
            Directories = scan.Directories,
            LogicalBytes = scan.LogicalBytes,
            Volumes = [.. scan.Volumes.Select((v, i) => new RedactedVolume($"volume-{i + 1}", v.Kind.ToString(), v.SupportsEstimates, v.TotalBytes, v.FreeBytes))],
            Categories = [.. findings.GroupBy(f => f.Category).OrderBy(g => g.Key).Select(g => new RedactedCategory(
                g.Key.ToString(), g.Count(), g.Sum(f => f.LogicalBytes),
                g.Count(f => Eligibility.Evaluate(f, volumes[f.VolumeId], policy, pins, scan.StartedAt).Count == 0),
                g.SelectMany(f => Eligibility.Evaluate(f, volumes[f.VolumeId], policy, pins, scan.StartedAt))
                    .GroupBy(c => c).OrderBy(c => c.Key).ToDictionary(c => c.Key.ToString(), c => (long)c.Count())))],
            Issues = scan.Issues.OrderBy(i => i.Key).ToDictionary(i => i.Key.ToString(), i => i.Value),
        };
    }
}

public sealed record RedactedVolume(string Alias, string Kind, bool SupportsEstimates, long? TotalBytes, long? FreeBytes);

public sealed record RedactedCategory(string Category, int Count, long LogicalBytes, int PassedProtections, IReadOnlyDictionary<string, long> Exclusions);

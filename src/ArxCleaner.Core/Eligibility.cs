namespace ArxCleaner.Core;

/// <summary>Applies non-negotiable protections. The planner only ever sees findings this returns nothing for.</summary>
public static class Eligibility
{
    public static IReadOnlyList<ExclusionCode> Evaluate(
        Finding finding, Volume volume, Policy policy, IReadOnlyCollection<Pin> pins, DateTimeOffset asOf)
    {
        var codes = new SortedSet<ExclusionCode>(finding.Protections);

        // A pin covers everything inside it, so pinning a project protects its caches too.
        if (pins.Any(p => p.VolumeKey == volume.Key && PathScope.PinCovers(p.Path, finding.Path)))
            codes.Add(ExclusionCode.Pinned);

        switch (finding.Disposition)
        {
            case Disposition.Protected:
                codes.Add(finding.Category == FindingCategory.PackageCache ? ExclusionCode.NeededOffline : ExclusionCode.ProtectedCategory);
                break;
            case Disposition.ReviewOnly when codes.Count == 0:
                codes.Add(ExclusionCode.ReviewOnly);
                break;
            case Disposition.Eligible:
                // A missing timestamp is not evidence of inactivity. A future one is not either.
                if (finding.LastActivity is not { } last) codes.Add(ExclusionCode.ActivityUnverifiable);
                else if (last > asOf.AddDays(-policy.RecentDays)) codes.Add(ExclusionCode.RecentActivity);
                if (policy.Offline && finding.Network != NetworkNeed.None) codes.Add(ExclusionCode.NeededOffline);
                if (finding.Confidence != Confidence.High) codes.Add(ExclusionCode.OwnershipUncertain);
                if (!volume.SupportsEstimates) codes.Add(ExclusionCode.UnsupportedVolume);
                break;
        }

        return [.. codes];
    }
}

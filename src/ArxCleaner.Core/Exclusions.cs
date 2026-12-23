namespace ArxCleaner.Core;

public sealed record Exclusion(ExclusionCode Code, string Title, string Explanation);

/// <summary>Plain-language wording for every reason an item can be left out of a plan.</summary>
public static class Exclusions
{
    public static Exclusion Describe(ExclusionCode code, Finding finding, Policy policy, DateTimeOffset asOf)
    {
        var (title, explanation) = code switch
        {
            ExclusionCode.ReviewOnly => ("Review only",
                "ArxCleaner cannot tell whether this is safe to lose, so it is listed for you to look at and is never proposed."),
            ExclusionCode.PersonalOrUnknownFile => ("Personal or unknown file",
                "This may be the only copy of something you made. Size and age alone are never treated as permission to remove it."),
            ExclusionCode.ProtectedCategory => ("Always protected",
                finding.Category == FindingCategory.LocalModel
                    ? "Local model weights can be large, slow to download again, or impossible to replace if you trained or modified them."
                    : "This kind of data is always protected."),
            ExclusionCode.ContainsProtectedData => ("Contains protected data",
                "Something inside looks like a database, key, repository, disk image, model or source file, so the whole folder is kept."),
            ExclusionCode.OwnershipUncertain => ("Ownership not proven",
                "The folder name matches, but its contents do not look the way the tool that normally creates it would leave them."),
            ExclusionCode.OnlineOnly => ("Stored online only",
                "The content is in cloud storage and uses little or no space here. Deleting it could delete the online copy, so use your sync app's own “free up space” option."),
            ExclusionCode.IncompleteCoverage => ("Not fully examined",
                "Part of this folder could not be read, so its contents and size are not known."),
            ExclusionCode.ActivityUnverifiable => ("Activity could not be verified",
                "Part of the owning project could not be examined, so it might be in use."),
            ExclusionCode.UnsupportedVolume => ("Drive type not supported",
                "This drive can share data between files in ways ArxCleaner cannot measure yet, so no space is promised."),
            ExclusionCode.Pinned => ("Pinned by you",
                "You asked to keep this. Pins are never relaxed to reach a goal."),
            ExclusionCode.RecentActivity => ("Recently active",
                finding.LastActivity is { } last
                    ? $"The last change seen was {Ago(last, asOf)}. Anything changed in the past {policy.RecentDays} days is treated as active."
                    : "This looks active."),
            ExclusionCode.NeededOffline => ("Needed offline",
                finding.Category == FindingCategory.PackageCache
                    ? "Builds on this computer read these packages directly. Without them, restoring a project needs the internet."
                    : "Getting this back may need the internet, and you asked for a plan that works offline."),
            ExclusionCode.OtherVolume => ("On another drive",
                "Removing this would free space on a different drive from the one you chose."),
            ExclusionCode.OverlapsAnotherItem => ("Already counted",
                "This is inside another item in the plan, so its size is not added again."),
            ExclusionCode.SharedOutsideSelection => ("Data is shared elsewhere",
                "The same data has another name outside this folder. Removing this name would release no space."),
            ExclusionCode.SpaceUnknown => ("Releasable space unknown",
                "ArxCleaner could not confirm that removing this would release any space, so it counts as zero."),
            _ => throw new ArgumentOutOfRangeException(nameof(code)),
        };
        return new Exclusion(code, title, explanation);
    }

    public static string Ago(DateTimeOffset when, DateTimeOffset asOf)
    {
        var days = (int)Math.Floor((asOf - when).TotalDays);
        return days switch
        {
            < 0 => "dated in the future",
            0 => "less than a day before the scan",
            1 => "1 day before the scan",
            _ => $"{days} days before the scan",
        };
    }
}

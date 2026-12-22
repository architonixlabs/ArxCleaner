namespace ArxCleaner.Core;

/// <summary>Sentences shared by the command line and the desktop app, so both explain a result identically.</summary>
public static class Narrator
{
    public const string SimulationNotice =
        "Simulation only. This version of ArxCleaner has no ability to delete, move or change your files.";

    public static string GoalSentence(Plan plan) => plan.Goal.Kind == GoalKind.FreeAdditional
        ? $"Free {ByteSize.Format(plan.Goal.Bytes)} more on {plan.Volume.Label}"
        : $"Reach {ByteSize.Format(plan.Goal.Bytes)} free on {plan.Volume.Label}, which has {ByteSize.Format(plan.Volume.FreeBytes ?? 0)} free now. That needs {ByteSize.Format(plan.RequiredBytes)} more";

    public static string OutcomeSentence(Plan plan, Proposal proposal)
    {
        if (plan.RequiredBytes == 0) return "The goal is already met. Nothing needs to be removed.";
        var parts = string.Join(" + ", proposal.Items.Select(i => ByteSize.Format(i.PotentialBytes)));
        if (proposal.ReachesGoal)
            return proposal.Items.Count == 1
                ? $"Feasible. One item of {parts} is enough."
                : $"Feasible. {proposal.Items.Count} items add up to {parts} = {ByteSize.Format(proposal.PotentialBytes)}.";
        return proposal.Items.Count == 0
            ? $"Not feasible. Nothing on this drive is eligible, so the whole {ByteSize.Format(proposal.ShortfallBytes)} is missing."
            : $"Falls short by {ByteSize.Format(proposal.ShortfallBytes)}. Everything eligible adds up to {parts} = {ByteSize.Format(proposal.PotentialBytes)}. The rest is protected and stays that way.";
    }

    public static string Items(int count) => count == 1 ? "1 item" : $"{count} items";

    public static string NothingFreedSentence =>
        "0 B has been freed. These are estimates of what permanent disposal could release. " +
        "Moving files to a trash or quarantine folder on the same drive would also release 0 B.";

    public static string StrategyName(PlanStrategy strategy) => strategy switch
    {
        PlanStrategy.LowestDisruption => "Lowest disruption",
        PlanStrategy.LeastRedownload => "Least re-download",
        PlanStrategy.FewestActions => "Fewest actions",
        _ => throw new ArgumentOutOfRangeException(nameof(strategy)),
    };

    public static string CategoryName(FindingCategory category) => category switch
    {
        FindingCategory.DotNetBuildOutput => ".NET build output",
        FindingCategory.AngularCache => "Angular build cache",
        FindingCategory.NodeDependencies => "Node dependencies",
        FindingCategory.PackageCache => "Package cache",
        FindingCategory.LocalModel => "Local AI model",
        FindingCategory.TemporaryData => "Temporary data",
        FindingCategory.CloudOnlyFile => "Online-only file",
        FindingCategory.LargeFile => "Large file",
        FindingCategory.OldFile => "Old file",
        FindingCategory.EmptyFolder => "Empty folder",
        FindingCategory.ExactDuplicates => "Exact duplicates",
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    public static string RecoveryName(RecoveryOption recovery) => recovery switch
    {
        RecoveryOption.Irreversible => "Cannot be brought back",
        RecoveryOption.Rebuildable => "Can be rebuilt (not an undo)",
        RecoveryOption.Redownloadable => "May be downloadable again",
        _ => throw new ArgumentOutOfRangeException(nameof(recovery)),
    };

    public static string NetworkName(NetworkNeed network) => network switch
    {
        NetworkNeed.None => "No download expected",
        NetworkNeed.Possible => "May need a download",
        NetworkNeed.Required => "Needs a download",
        _ => throw new ArgumentOutOfRangeException(nameof(network)),
    };

    public static string IssueName(ScanIssueCode code) => code switch
    {
        ScanIssueCode.LinkSkipped => "Link not followed",
        ScanIssueCode.MountBoundary => "Another drive, not entered",
        ScanIssueCode.CloudFolderSkipped => "Cloud folder not opened",
        ScanIssueCode.SpecialFile => "Special file ignored",
        ScanIssueCode.OwnStateSkipped => "ArxCleaner's own data",
        ScanIssueCode.AccessDenied => "No permission to read",
        ScanIssueCode.Disappeared => "Disappeared during the scan",
        ScanIssueCode.IdentityChanged => "Replaced during the scan",
        ScanIssueCode.UnrepresentableName => "Name is not valid text",
        ScanIssueCode.PathTooLong => "Path too long",
        ScanIssueCode.IoError => "Could not be read",
        _ => throw new ArgumentOutOfRangeException(nameof(code)),
    };

    public static string Describe(Finding finding, DateTimeOffset asOf)
    {
        var activity = finding.LastActivity is { } last && finding.Disposition == Disposition.Eligible
            ? $" The newest change seen in its project was {Exclusions.Ago(last, asOf)}."
            : "";
        return $"{finding.Reason}{activity} {finding.Consequence}";
    }
}

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArxCleaner.Application;
using ArxCleaner.Core;
using ArxCleaner.Storage;

namespace ArxCleaner.Cli;

/// <summary>Writes results as text or as versioned JSON. Never decides anything.</summary>
public sealed class Renderer(TextWriter output, OutputFormat format)
{
    /// <summary>Raise the first number when a field is removed or changes meaning.</summary>
    public const string SchemaVersion = "1.0";
    private const int TextListLimit = 15;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        // Keeps non-English names readable. The output is a JSON document and is never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private bool IsJson => format == OutputFormat.Json;

    private void Json(string type, object data) =>
        output.WriteLine(JsonSerializer.Serialize(new { schemaVersion = SchemaVersion, type, data }, Options));

    public void Message(string text)
    {
        if (IsJson) Json("message", new { text }); else output.WriteLine(text);
    }

    public void Demo(ScanSession? real, ScanSession scan, Plan plan, PlanStrategy strategy)
    {
        if (IsJson)
        {
            Json("demo", new { realFixture = real is null ? null : new { real.Id, real.Files, real.LogicalBytes }, scan, recommendedStrategy = strategy, plan });
            return;
        }

        output.WriteLine("Demonstration on a made-up computer. Your own files were not looked at.");
        if (real is not null)
            output.WriteLine($"Checked the scanner on {real.Files} small real files ({ByteSize.Format(real.LogicalBytes)}) in a private temporary folder, now removed. Scan {real.Id}");
        output.WriteLine($"The large sizes below exist only as descriptions. Scan {scan.Id}");
        output.WriteLine();
        PlanText(plan, strategy);
        output.WriteLine();
        output.WriteLine("Try next:");
        output.WriteLine($"  arxcleaner plan --scan {scan.Id} --volume C --free-additional 25GiB");
        output.WriteLine($"  arxcleaner plan --scan {scan.Id} --volume C --reach-free 20GiB");
        if (plan.Excluded.Count > 0) output.WriteLine($"  arxcleaner explain --scan {scan.Id} --finding {plan.Excluded[0].FindingId}");
    }

    public void Plan(Plan plan, PlanStrategy strategy)
    {
        if (IsJson) Json("plan", new { recommendedStrategy = strategy, plan }); else PlanText(plan, strategy);
    }

    private void PlanText(Plan plan, PlanStrategy strategy)
    {
        var proposal = plan.For(strategy);
        output.WriteLine(Narrator.GoalSentence(plan) + ".");
        output.WriteLine(Narrator.OutcomeSentence(plan, proposal));
        output.WriteLine();
        if (proposal.Items.Count > 0)
        {
            output.WriteLine($"Proposed ({Narrator.StrategyName(strategy)})");
            foreach (var item in proposal.Items)
            {
                output.WriteLine($"  {ByteSize.Format(item.PotentialBytes),10}  {Narrator.CategoryName(item.Category)} · {Narrator.NetworkName(item.Network)} · {Narrator.RecoveryName(item.Recovery)}");
                foreach (var path in item.Paths) output.WriteLine($"{"",12}  {Safe(path)}  [{item.Id}]");
            }

            output.WriteLine();
        }

        Row("Potential space after permanent disposal", ByteSize.Format(proposal.PotentialBytes));
        Row("Missing from the goal", ByteSize.Format(proposal.ShortfallBytes));
        Row("Actually freed so far", ByteSize.Format(plan.ActuallyFreedBytes));
        Row("Freed by moving to a trash folder on this drive", ByteSize.Format(plan.SameVolumeStagingReleasesBytes));
        output.WriteLine(Narrator.SimulationNotice);

        var others = plan.Proposals.Where(p => p.Strategy != strategy).ToList();
        if (plan.RequiredBytes > 0 && proposal.Items.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Other strategies");
            foreach (var other in others)
            {
                var same = other.Items.Select(i => i.Id).SequenceEqual(proposal.Items.Select(i => i.Id));
                output.WriteLine($"  {Narrator.StrategyName(other.Strategy)}: " + (same ? "the same items" : $"{Narrator.Items(other.Items.Count)}, {ByteSize.Format(other.PotentialBytes)}, missing {ByteSize.Format(other.ShortfallBytes)}"));
            }
        }

        if (plan.Excluded.Count == 0) return;
        output.WriteLine();
        output.WriteLine($"Left out ({plan.Excluded.Count})");
        foreach (var item in plan.Excluded.Take(TextListLimit))
            output.WriteLine($"  {ByteSize.Format(item.LogicalBytes),10}  {Safe(item.Path)}  [{item.FindingId}]\n{"",12}  {string.Join("; ", item.Reasons.Select(r => r.Title))}");
        More(plan.Excluded.Count);
    }

    public void Scan(ScanSession scan, IReadOnlyList<Finding> findings, IReadOnlyList<ScanIssue> issues)
    {
        if (IsJson) { Json("scan", new { scan, findings, issues }); return; }
        output.WriteLine($"Scan {scan.Id}");
        Row("Folders scanned", string.Join(", ", scan.Roots.Select(Safe)));
        Row("Files", scan.Files.ToString("N0", CultureInfo.InvariantCulture));
        Row("Size of files", ByteSize.Format(scan.LogicalBytes));
        Row("Space used on the drive", ByteSize.Format(scan.AllocatedBytes));
        Row("Coverage", scan.IsComplete ? "Complete" : "Incomplete");
        foreach (var volume in scan.Volumes)
            Row($"Drive {volume.Id} ({volume.FileSystem})", $"{(volume.FreeBytes is { } free ? ByteSize.Format(free) : "unknown")} free" + (volume.SupportsEstimates ? "" : ", space estimates not supported"));
        if (scan.Kinds.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("By type");
            foreach (var kind in scan.Kinds) output.WriteLine($"  {ByteSize.Format(kind.LogicalBytes),10}  {kind.Kind} ({kind.Files})");
        }

        if (findings.Count > 0)
        {
            output.WriteLine();
            output.WriteLine($"Findings ({findings.Count})");
            foreach (var finding in findings.OrderByDescending(f => f.LogicalBytes).ThenBy(f => f.Path, StringComparer.Ordinal).Take(TextListLimit))
                output.WriteLine($"  {ByteSize.Format(finding.LogicalBytes),10}  {Narrator.CategoryName(finding.Category)}: {Safe(finding.Path)}  [{finding.Id}]");
            More(findings.Count);
        }

        if (scan.Issues.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Not examined");
            foreach (var (code, count) in scan.Issues.OrderBy(i => i.Key)) output.WriteLine($"  {count,10}  {Narrator.IssueName(code)}");
        }

        if (scan.TruncatedLists.Count > 0) output.WriteLine($"\nOnly the largest entries were kept for: {string.Join(", ", scan.TruncatedLists)}.");
        output.WriteLine($"\nNext: arxcleaner plan --scan {scan.Id}{(scan.Volumes.Count > 1 ? " --volume <drive>" : "")} --free-additional 5GiB");
    }

    public void Explanation(FindingExplanation explanation)
    {
        if (IsJson) { Json("explanation", explanation); return; }
        var finding = explanation.Finding;
        output.WriteLine(Safe(finding.Path));
        output.WriteLine(explanation.Summary);
        output.WriteLine();
        Row("What it looks like", Narrator.CategoryName(finding.Category));
        Row("Certainty about what it is", finding.Confidence.ToString());
        Row("Risk if it is lost", finding.Risk.ToString());
        Row("Getting it back", $"{Narrator.RecoveryName(finding.Recovery)}. {Narrator.NetworkName(finding.Network)}");
        Row("Size of files", ByteSize.Format(finding.LogicalBytes));
        Row("Space only this item uses", ByteSize.Format(finding.ExclusiveBytes));
        Row("Uncertain, counted as zero", ByteSize.Format(finding.UncertainBytes));
        Row("Source of the estimate", finding.EstimateSource);
        if (finding.Rule is { } rule) Row("Rule", $"{rule.Id} {rule.Version}");
        output.WriteLine();
        output.WriteLine("Evidence");
        foreach (var evidence in finding.Evidence) output.WriteLine("  - " + Safe(evidence.Detail));
        output.WriteLine();
        if (explanation.PassedProtections) { output.WriteLine("Eligible in a simulation. It passed every protection."); return; }
        output.WriteLine("Why it is left out");
        foreach (var exclusion in explanation.Exclusions) output.WriteLine($"  - {exclusion.Title}. {exclusion.Explanation}");
    }

    public void Comparison(ScanComparison comparison)
    {
        if (IsJson) { Json("comparison", comparison); return; }
        output.WriteLine($"{comparison.BeforeId} → {comparison.AfterId}");
        foreach (var warning in comparison.Warnings) output.WriteLine("Not directly comparable: " + warning);
        Row("Change in size of files", ByteSize.FormatDelta(comparison.LogicalDeltaBytes));
        Row("Change in number of files", comparison.FilesDelta.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture));
        foreach (var volume in comparison.Volumes)
            Row($"Change in free space on {volume.VolumeId}", volume.DeltaBytes is { } delta ? ByteSize.FormatDelta(delta) : "unknown");
        output.WriteLine();
        foreach (var category in comparison.Categories)
            output.WriteLine($"  {ByteSize.FormatDelta(category.DeltaBytes),12}  {Narrator.CategoryName(category.Category)} ({category.BeforeCount} → {category.AfterCount})");
        output.WriteLine();
        output.WriteLine(comparison.Attribution);
    }

    public void Report(RedactedReport report) => Json("redactedReport", report);

    public void Pins(IReadOnlyList<Pin> pins)
    {
        if (IsJson) { Json("pins", pins.Select(p => new { p.Path, p.CreatedAt, demo = p.VolumeKey.StartsWith("demo:", StringComparison.Ordinal) })); return; }
        if (pins.Count == 0) output.WriteLine("Nothing is pinned.");
        foreach (var pin in pins) output.WriteLine(Safe(pin.Path) + (pin.VolumeKey.StartsWith("demo:", StringComparison.Ordinal) ? "  (demonstration)" : ""));
    }

    public void History(IReadOnlyList<ScanListEntry> scans)
    {
        if (IsJson) { Json("history", scans); return; }
        if (scans.Count == 0) output.WriteLine("No saved scans.");
        foreach (var scan in scans)
            output.WriteLine($"{scan.Id}  {scan.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}  {ByteSize.Format(scan.LogicalBytes),10}  {(scan.Source == ScanSource.Demo ? "demonstration" : Safe(scan.Roots))}");
    }

    private void Row(string label, string value) => output.WriteLine($"{label + ":",-49} {value}");

    private void More(int count)
    {
        if (count > TextListLimit) output.WriteLine($"  … and {count - TextListLimit} more. Use --format json for all of them.");
    }

    /// <summary>File names can contain terminal control codes. Show them as visible symbols instead of running them.</summary>
    public static string Safe(string text)
    {
        if (!text.Any(NeedsEscape)) return text;
        var builder = new StringBuilder(text.Length);
        foreach (var c in text) builder.Append(NeedsEscape(c) ? $"\\u{(int)c:x4}" : c);
        return builder.ToString();
    }

    private static bool NeedsEscape(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069');
}

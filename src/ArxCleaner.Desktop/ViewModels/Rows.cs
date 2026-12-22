using System.Globalization;
using ArxCleaner.Core;
using ArxCleaner.Storage;

namespace ArxCleaner.Desktop.ViewModels;

// Display-only rows. Sizes are formatted once here so lists scroll without repeated work.

public sealed record PlanItemRow(PlanItem Item)
{
    public string Id => Item.FindingIds[0];
    public string Title => Narrator.CategoryName(Item.Category);
    public string Path => string.Join("\n", Item.Paths);
    public string Size => ByteSize.Format(Item.PotentialBytes);
    public string Detail => $"{Narrator.NetworkName(Item.Network)}. {Narrator.RecoveryName(Item.Recovery)}.";
    public string DetailsLabel => $"Details for {Title}, {Path}";
}

public sealed record ExcludedRow(ExcludedFinding Item)
{
    public string Id => Item.FindingId;
    public string Path => Item.Path;
    public string Kind => Narrator.CategoryName(Item.Category);
    public string Size => ByteSize.Format(Item.LogicalBytes);
    public string Why => string.Join(", ", Item.Reasons.Select(r => r.Title));
}

public sealed record StrategyRow(PlanStrategy Strategy, string Name, string Outcome);

public sealed record FindingRow(Finding Finding)
{
    public string Id => Finding.Id;
    public string Path => Finding.Path;
    public string Kind => Narrator.CategoryName(Finding.Category);
    public string Size => ByteSize.Format(Finding.LogicalBytes);
    public string Changed => Finding.LastActivity?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}

public sealed record FolderRow(DirectoryRow Row, long ParentBytes)
{
    public string Name => Row.Name;
    public string Size => ByteSize.Format(Row.LogicalBytes);
    public string Allocated => ByteSize.Format(Row.AllocatedBytes);
    public double Share => ParentBytes > 0 ? 100.0 * Row.LogicalBytes / ParentBytes : 0;
    public string ShareText => Share.ToString("0", CultureInfo.InvariantCulture) + "%";
    public string Files => Row.Files.ToString("N0", CultureInfo.InvariantCulture);
    public string Newest => Row.Newest?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public string Note => Row.Incomplete ? "Not fully examined" : "";
}

public sealed record KindRow(string Kind, string Size, string Files);

public sealed record IssueRow(ScanIssue Issue)
{
    public string Reason => Narrator.IssueName(Issue.Code);
    public string Effect => Issue.Code.IsError() ? "Results are incomplete" : "Left out on purpose";
    public string Path => Issue.Path;
}

public sealed record ScanRow(ScanListEntry Entry)
{
    public string Id => Entry.Id;
    public string When => Entry.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
    public string Scope => Entry.Source == ScanSource.Demo ? "Demonstration" : Entry.Roots;
    public string Size => ByteSize.Format(Entry.LogicalBytes);
    public override string ToString() => $"{When} · {Scope} · {Size}";
}

public sealed record PinRow(Pin Pin)
{
    public string Path => Pin.Path;
    public string Note => Pin.VolumeKey.StartsWith("demo:", StringComparison.Ordinal) ? "Demonstration" : "";
    public string RemoveLabel => "Remove pin from " + Pin.Path;
}

public sealed record FilterOption(string Name, FindingCategory? Category = null, FindingTags Tag = FindingTags.None)
{
    public override string ToString() => Name;
}

public sealed record SortOption(string Name, FindingSort Sort, bool Ascending)
{
    public override string ToString() => Name;
}

public sealed record FactRow(string Label, string Value);

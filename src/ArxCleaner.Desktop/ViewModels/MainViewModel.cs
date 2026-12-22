using System.Collections.ObjectModel;
using System.Text.Json;
using ArxCleaner.Application;
using ArxCleaner.Application.Demo;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArxCleaner.Desktop.ViewModels;

/// <summary>What the view model needs from a window. Replaced in tests.</summary>
public interface IDialogs
{
    Task<string?> PickFolderAsync();
    /// <summary>Lets the user choose where to save, then writes the text. Returns false if they cancelled.</summary>
    Task<bool> SaveTextAsync(string suggestedName, string content);
}

#pragma warning disable CA1001 // Each scan disposes its own cancellation source when it ends.
public sealed partial class MainViewModel : ObservableObject
#pragma warning restore CA1001
{
    private const int PageSize = 200;
    private static readonly JsonSerializerOptions ReportJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly ArxService _service;
    private readonly IDialogs _dialogs;
    private readonly Stack<DirectoryRow> _trail = new();
    private CancellationTokenSource? _scanning;
    private int _planVersion, _itemsVersion;
    private bool _loading;

    public MainViewModel(ArxService service, IDialogs dialogs)
    {
        (_service, _dialogs) = (service, dialogs);
        // Property hooks would otherwise save half-initialised settings.
        _loading = true;
        var settings = service.Settings;
        RecentDays = settings.RecentDays;
        ThemeIndex = settings.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        Filter = Filters[0];
        Sort = Sorts[0];
        _loading = false;
        App.ApplyTheme(settings.Theme);
        RefreshHistory();
    }

    // Scan state

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasScan), nameof(NoScan), nameof(ScanSummary), nameof(IsDemo), nameof(CoverageNote), nameof(HasCoverageNote))]
    public partial ScanSession? Scan { get; private set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotBusy)), NotifyCanExecuteChangedFor(nameof(RunDemoCommand), nameof(ChooseFolderCommand), nameof(OpenScanCommand), nameof(ClearHistoryCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty] public partial string Progress { get; private set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMessage))] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool IncludeDuplicates { get; set; }

    public bool NotBusy => !IsBusy;
    public bool HasMessage => Message.Length > 0;
    public bool HasScan => Scan is not null;
    public bool NoScan => Scan is null;
    public bool IsDemo => Scan?.Source == ScanSource.Demo;
    public string ScanSummary => Scan is null ? "" : (IsDemo ? "Demonstration on a made-up computer" : string.Join(", ", Scan.Roots)) + $" · {Scan.Files:N0} files · {ByteSize.Format(Scan.LogicalBytes)}";
    public bool HasCoverageNote => CoverageNote.Length > 0;
    public string CoverageNote => Scan is null ? "" : string.Join(" ", new[]
    {
        Scan.IsComplete ? "" : "Some items could not be examined, so results are incomplete. Affected folders are never proposed.",
        Scan.TruncatedLists.Count == 0 ? "" : $"Only the largest entries were kept for: {string.Join(", ", Scan.TruncatedLists)}.",
        Scan.Volumes.All(v => v.SupportsEstimates) ? "" : "At least one drive uses a file system where space estimates are not supported yet, so nothing on it is proposed.",
    }.Where(s => s.Length > 0));

    public static string SimulationNotice => Narrator.SimulationNotice;
    public static string NothingFreed => Narrator.NothingFreedSentence;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task RunDemoAsync() => RunScanAsync((progress, stop) => _service.RunDemoAsync(DemoScenario.Developer, progress, stop));

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ChooseFolderAsync()
    {
        if (await _dialogs.PickFolderAsync() is not { } folder) return;
        var duplicates = IncludeDuplicates ? new DuplicateOptions(ByteSize.MiB) : null;
        await RunScanAsync((progress, stop) => _service.ScanAsync([folder], duplicates, progress, stop));
    }

    [RelayCommand]
    private void CancelScan() => _scanning?.Cancel();

    private async Task RunScanAsync(Func<IProgress<ScanProgress>, CancellationToken, Task<ScanSession>> scan)
    {
        using var stop = _scanning = new CancellationTokenSource();
        IsBusy = true;
        Message = "";
        Progress = "Starting";
        try
        {
            var progress = new Progress<ScanProgress>(p => { if (IsBusy) Progress = $"{p.Stage}. {p.Files:N0} files, {ByteSize.Format(p.LogicalBytes)}"; });
            var session = await scan(progress, stop.Token);
            await ShowAsync(session);
            RefreshHistory();
        }
#pragma warning disable CA1031 // The window is the last place an error can be explained.
        catch (Exception e) { Message = Explained(e); }
        finally
        {
            IsBusy = false;
            Progress = "";
            _scanning = null;
        }
    }

    /// <summary>Unexpected failures name only the error type, because their text can contain file names.</summary>
    private static string Explained(Exception e) => e switch
    {
        OperationCanceledException => "Scan cancelled. Nothing was saved.",
        UnsafeRootException or StorageException or NotFoundException or PlatformNotSupportedException => e.Message,
        _ => $"Something went wrong ({e.GetType().Name}). Your files were not touched. Please try again.",
    };

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e)
        {
            Message = Explained(e);
        }
#pragma warning restore CA1031
    }

    private async Task ShowAsync(ScanSession session)
    {
        _loading = true;
        CloseDrawer();
        Scan = session;
        Volumes = session.Volumes;
        SelectedVolume = session.Volumes[0];
        _loading = false;
        Kinds = [.. session.Kinds.Select(k => new KindRow(k.Kind, ByteSize.Format(k.LogicalBytes), k.Files.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)))];
        Issues = [.. (await Task.Run(() => _service.GetIssues(session.Id))).Select(i => new IssueRow(i))];
        _trail.Clear();
        await LoadFoldersAsync();
        await ReloadItemsAsync();
        await ReplanAsync();
        if (Selected is null) Tab = 0;
    }

    [ObservableProperty] public partial int Tab { get; set; }

    // Goal and plan

    [ObservableProperty] public partial IReadOnlyList<Volume> Volumes { get; private set; } = [];
    [ObservableProperty] public partial Volume? SelectedVolume { get; set; }
    /// <summary>Accepts anything <see cref="ByteSize.TryParse"/> does. A bare number means GiB.</summary>
    [ObservableProperty] public partial string GoalText { get; set; } = "20";
    [ObservableProperty] public partial string GoalError { get; private set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFreeAdditional))] public partial bool IsReachFree { get; set; }
    [ObservableProperty] public partial bool Offline { get; set; }
    [ObservableProperty] public partial StrategyRow? SelectedStrategy { get; set; }
    [ObservableProperty] public partial IReadOnlyList<StrategyRow> Strategies { get; private set; } = [];
    [ObservableProperty] public partial Plan? Plan { get; private set; }
    [ObservableProperty] public partial Proposal? Proposal { get; private set; }
    [ObservableProperty] public partial string GoalSentence { get; private set; } = "";
    [ObservableProperty] public partial string Outcome { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<PlanItemRow> Proposed { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ExcludedRow> Excluded { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<FactRow> Figures { get; private set; } = [];

    public bool IsFreeAdditional
    {
        get => !IsReachFree;
        set => IsReachFree = !value;
    }

    partial void OnSelectedVolumeChanged(Volume? value) => Replan();
    partial void OnGoalTextChanged(string value) => Replan();
    partial void OnIsReachFreeChanged(bool value) => Replan();
    partial void OnOfflineChanged(bool value) => Replan();

    partial void OnSelectedStrategyChanged(StrategyRow? value)
    {
        if (!_loading && value is not null) ShowProposal(value.Strategy);
    }

    private void Replan()
    {
        if (!_loading && Scan is not null) _ = ReplanAsync();
    }

    public static bool TryParseGoal(string text, out long bytes)
    {
        var bare = text.Trim();
        return ByteSize.TryParse(bare.Length > 0 && char.IsAsciiDigit(bare[^1]) ? bare + "GiB" : bare, out bytes) && bytes > 0;
    }

    private async Task ReplanAsync()
    {
        if (Scan is not { } scan || SelectedVolume is not { } volume) return;
        // Typing quickly starts several plans. Only the newest one may be shown.
        var version = ++_planVersion;
        if (!TryParseGoal(GoalText, out var bytes)) { GoalError = "Enter a size such as 20 or 500MiB."; return; }
        if (IsReachFree && volume.FreeBytes is null) { GoalError = "Free space on this drive is unknown. Use “Free this much more”."; return; }
        GoalError = "";
        var request = new PlanRequest
        {
            VolumeId = volume.Id,
            Goal = new Goal(IsReachFree ? GoalKind.ReachFree : GoalKind.FreeAdditional, bytes),
            Policy = new Policy { RecentDays = RecentDays, Offline = Offline },
        };
        await TryAsync(async () =>
        {
            var plan = await Task.Run(() => _service.CreatePlan(scan.Id, request));
            if (version != _planVersion) return;
            var strategy = SelectedStrategy?.Strategy ?? PlanStrategy.LowestDisruption;
            Plan = plan;
            GoalSentence = Narrator.GoalSentence(plan);
            Excluded = [.. plan.Excluded.Select(e => new ExcludedRow(e))];
            _loading = true;
            Strategies = [.. plan.Proposals.Select(p => new StrategyRow(p.Strategy, Narrator.StrategyName(p.Strategy),
                p.ReachesGoal ? $"{Narrator.Items(p.Items.Count)}, {ByteSize.Format(p.PotentialBytes)}" : $"{ByteSize.Format(p.PotentialBytes)}, {ByteSize.Format(p.ShortfallBytes)} short"))];
            SelectedStrategy = Strategies.Single(s => s.Strategy == strategy);
            _loading = false;
            ShowProposal(strategy);
        });
    }

    private void ShowProposal(PlanStrategy strategy)
    {
        if (Plan is not { } plan) return;
        var proposal = plan.For(strategy);
        Outcome = Narrator.OutcomeSentence(plan, proposal);
        Proposed = [.. proposal.Items.Select(i => new PlanItemRow(i))];
        Figures =
        [
            new("Potential space after permanent disposal", ByteSize.Format(proposal.PotentialBytes)),
            new("Missing from the goal", ByteSize.Format(proposal.ShortfallBytes)),
            new("Actually freed so far", ByteSize.Format(plan.ActuallyFreedBytes)),
            new("Freed by moving to a trash folder on this drive", ByteSize.Format(plan.SameVolumeStagingReleasesBytes)),
        ];
        Proposal = proposal;
    }

    // Details drawer

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDrawerOpen), nameof(DrawerHeading), nameof(DrawerFacts), nameof(DrawerPath), nameof(IsPinnedHere), nameof(CanPin))]
    public partial FindingExplanation? Selected { get; private set; }

    public bool IsDrawerOpen => Selected is not null;
    public string DrawerHeading => Selected is null ? "" : Selected.PassedProtections ? "Eligible in a simulation" : "Why it is left out";
    public string DrawerPath => Selected?.Finding.Path ?? "";
    public bool IsPinnedHere => Selected is { } s && _service.GetPins().Any(p => p.VolumeKey == s.Volume.Key && p.Path == s.Finding.Path);
    public bool CanPin => IsDrawerOpen && !IsPinnedHere;

    public IReadOnlyList<FactRow> DrawerFacts => Selected?.Finding is not { } f ? [] :
    [
        new("What it looks like", Narrator.CategoryName(f.Category)),
        new("Certainty about what it is", f.Confidence.ToString()),
        new("Risk if it is lost", f.Risk.ToString()),
        new("Getting it back", $"{Narrator.RecoveryName(f.Recovery)}. {Narrator.NetworkName(f.Network)}."),
        new("Size of files", ByteSize.Format(f.LogicalBytes)),
        new("Space only this item uses", ByteSize.Format(f.ExclusiveBytes)),
        new("Uncertain, counted as zero", ByteSize.Format(f.UncertainBytes)),
        new("Source of the estimate", f.EstimateSource),
        new("Rule", f.Rule is { } r ? $"{r.Id} {r.Version}" : "None"),
    ];

    [RelayCommand]
    private Task ExplainAsync(string? findingId) => findingId is null || Scan is not { } scan ? Task.CompletedTask : TryAsync(async () =>
        Selected = await Task.Run(() => _service.Explain(scan.Id, findingId, new Policy { RecentDays = RecentDays, Offline = Offline })));

    [RelayCommand]
    private void CloseDrawer() => Selected = null;

    [RelayCommand]
    private Task TogglePinAsync() => Scan is not { } scan || Selected is not { } selected ? Task.CompletedTask : TryAsync(async () =>
    {
        var id = selected.Finding.Id;
        var pinned = IsPinnedHere;
        await Task.Run(() => { if (pinned) _service.UnpinFinding(scan.Id, id); else _service.PinFinding(scan.Id, id); });
        RefreshPins();
        await ReplanAsync();
        await ExplainAsync(id);
    });

    // Folders

    [ObservableProperty] public partial IReadOnlyList<FolderRow> Folders { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGoUp)), NotifyCanExecuteChangedFor(nameof(FolderUpCommand))] public partial string FolderPath { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<KindRow> Kinds { get; private set; } = [];
    public bool CanGoUp => _trail.Count > 0;

    [RelayCommand]
    private Task OpenFolderAsync(FolderRow? row) => row is null || row.Row.Directories == 0 ? Task.CompletedTask : TryAsync(() =>
    {
        _trail.Push(row.Row);
        return LoadFoldersAsync();
    });

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private Task FolderUpAsync() => TryAsync(() =>
    {
        _trail.TryPop(out _);
        return LoadFoldersAsync();
    });

    private async Task LoadFoldersAsync()
    {
        if (Scan is not { } scan) return;
        _trail.TryPeek(out var current);
        var rows = await Task.Run(() => _service.GetFolders(scan.Id, current?.Id ?? 0, current?.Path ?? ""));
        var total = current?.LogicalBytes ?? scan.LogicalBytes;
        Folders = [.. rows.Select(r => new FolderRow(r, total))];
        // Set last: it also refreshes whether "up" is available.
        FolderPath = current?.Path ?? "Scanned folders";
        OnPropertyChanged(nameof(CanGoUp));
        FolderUpCommand.NotifyCanExecuteChanged();
    }

    // Items

    public IReadOnlyList<FilterOption> Filters { get; } =
    [
        new("Everything found"), new("Large files", Tag: FindingTags.Large), new("Old files", Tag: FindingTags.Old), new("Empty folders", FindingCategory.EmptyFolder),
        .. new[] { FindingCategory.DotNetBuildOutput, FindingCategory.AngularCache, FindingCategory.NodeDependencies, FindingCategory.PackageCache, FindingCategory.LocalModel, FindingCategory.TemporaryData, FindingCategory.CloudOnlyFile, FindingCategory.ExactDuplicates }
            .Select(c => new FilterOption(Narrator.CategoryName(c), c)),
    ];

    public IReadOnlyList<SortOption> Sorts { get; } =
    [
        new("Largest first", FindingSort.LogicalSize, false), new("Oldest first", FindingSort.LastActivity, true), new("Name", FindingSort.Path, true),
    ];

    [ObservableProperty] public partial FilterOption Filter { get; set; }
    [ObservableProperty] public partial SortOption Sort { get; set; }
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string ItemsSummary { get; private set; } = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))] public partial bool HasMoreItems { get; private set; }
    public ObservableCollection<FindingRow> Items { get; } = [];

    partial void OnFilterChanged(FilterOption value) => _ = ReloadItemsAsync();
    partial void OnSortChanged(SortOption value) => _ = ReloadItemsAsync();
    partial void OnSearchChanged(string value) => _ = ReloadItemsAsync();

    private Task ReloadItemsAsync() => LoadItemsAsync(reset: true);

    [RelayCommand(CanExecute = nameof(HasMoreItems))]
    private Task LoadMoreAsync() => LoadItemsAsync(reset: false);

    private Task LoadItemsAsync(bool reset) => Scan is not { } scan || Filter is null || Sort is null ? Task.CompletedTask : TryAsync(async () =>
    {
        var version = ++_itemsVersion;
        var query = new FindingQuery { Category = Filter.Category, Tag = Filter.Tag, PathContains = Search, Sort = Sort.Sort, Ascending = Sort.Ascending, Limit = PageSize, Offset = reset ? 0 : Items.Count };
        var (rows, total) = await Task.Run(() => _service.QueryFindings(scan.Id, query));
        if (version != _itemsVersion) return;
        if (reset) Items.Clear();
        foreach (var row in rows) Items.Add(new FindingRow(row));
        HasMoreItems = Items.Count < total;
        ItemsSummary = total == 0 ? "Nothing matches." : $"Showing {Items.Count:N0} of {total:N0}";
    });

    // Not examined

    [ObservableProperty] public partial IReadOnlyList<IssueRow> Issues { get; private set; } = [];

    // History, comparison and report

    [ObservableProperty] public partial IReadOnlyList<ScanRow> History { get; private set; } = [];
    [ObservableProperty] public partial ScanRow? CompareBefore { get; set; }
    [ObservableProperty] public partial ScanRow? CompareAfter { get; set; }
    [ObservableProperty] public partial IReadOnlyList<FactRow> ComparisonRows { get; private set; } = [];
    [ObservableProperty] public partial string ComparisonNote { get; private set; } = "";
    [ObservableProperty] public partial bool ConfirmClear { get; set; }

    private void RefreshHistory()
    {
        History = [.. _service.ListScans().Select(s => new ScanRow(s))];
        RefreshPins();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task OpenScanAsync(string? id) => id is null ? Task.CompletedTask : TryAsync(async () =>
    {
        Message = "";
        await ShowAsync(await Task.Run(() => _service.GetScan(id)));
    });

    [RelayCommand]
    private Task CompareAsync() => TryAsync(async () =>
    {
        if (CompareBefore is not { } before || CompareAfter is not { } after || before.Id == after.Id)
        {
            ComparisonRows = [];
            ComparisonNote = "Choose two different scans.";
            return;
        }

        var result = await Task.Run(() => _service.Compare(before.Id, after.Id));
        ComparisonNote = string.Join(" ", [.. result.Warnings.Select(w => "Not directly comparable: " + w), result.Attribution]);
        ComparisonRows =
        [
            new("Size of files", ByteSize.FormatDelta(result.LogicalDeltaBytes)),
            .. result.Volumes.Select(v => new FactRow($"Free space on {v.VolumeId}", v.DeltaBytes is { } d ? ByteSize.FormatDelta(d) : "Unknown")),
            .. result.Categories.Select(c => new FactRow($"{Narrator.CategoryName(c.Category)} ({c.BeforeCount} → {c.AfterCount})", ByteSize.FormatDelta(c.DeltaBytes))),
        ];
    });

    [RelayCommand]
    private Task ExportReportAsync() => Scan is not { } scan ? Task.CompletedTask : TryAsync(async () =>
    {
        var report = await Task.Run(() => _service.CreateReport(scan.Id));
        var json = JsonSerializer.Serialize(new { schemaVersion = "1.0", type = "redactedReport", data = report }, ReportJson);
        try
        {
            if (await _dialogs.SaveTextAsync("arxcleaner-report.json", json)) Message = "Report saved. It contains totals only, with no names or paths.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = "The report could not be saved there. Choose another folder."; }
    });

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task ClearHistoryAsync() => TryAsync(async () =>
    {
        ConfirmClear = false;
        await Task.Run(_service.ClearHistory);
        CloseDrawer();
        Scan = null;
        Plan = null;
        Proposal = null;
        ComparisonRows = [];
        ComparisonNote = "";
        Tab = 0;
        RefreshHistory();
        Message = "Scan history cleared. Pins and settings were kept.";
    });

    // Settings

    [ObservableProperty] public partial IReadOnlyList<PinRow> Pins { get; private set; } = [];
    [ObservableProperty] public partial int RecentDays { get; set; }
    [ObservableProperty] public partial int ThemeIndex { get; set; }

    private void RefreshPins() => Pins = [.. _service.GetPins().Select(p => new PinRow(p))];

    [RelayCommand]
    private Task RemovePinAsync(PinRow? row) => row is null ? Task.CompletedTask : TryAsync(async () =>
    {
        await Task.Run(() => _service.RemovePin(row.Pin));
        RefreshPins();
        await ReplanAsync();
    });

    partial void OnRecentDaysChanged(int value)
    {
        SaveSettings();
        Replan();
    }

    partial void OnThemeIndexChanged(int value)
    {
        App.ApplyTheme(ThemeName);
        SaveSettings();
    }

    private string ThemeName => ThemeIndex switch { 1 => "light", 2 => "dark", _ => "system" };

    private void SaveSettings()
    {
        if (_loading) return;
        try
        {
            var current = _service.Settings;
            var updated = current with { RecentDays = Math.Clamp(RecentDays, 1, 3650), Theme = ThemeName };
            if (updated != current) _service.Settings = updated;
        }
        catch (StorageException e) { Message = e.Message; }
    }
}

using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading.Channels;
using ArxCleaner.Application.Demo;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;

namespace ArxCleaner.Application;

public sealed class NotFoundException(string message) : Exception(message);

public sealed record AppSettings
{
    public int RecentDays { get; init; } = Policy.DefaultRecentDays;
    public int KeepScans { get; init; } = 20;
    public int KeepDays { get; init; } = 90;
    /// <summary>"system", "light" or "dark".</summary>
    public string Theme { get; init; } = "system";
}

public sealed record FindingExplanation(Finding Finding, Volume Volume, string Summary, IReadOnlyList<Exclusion> Exclusions)
{
    public bool PassedProtections => Exclusions.Count == 0;
}

public sealed record DuplicateOptions(long MinimumBytes);

/// <summary>Everything the command line and the desktop app can do. Both use only this class.</summary>
public sealed class ArxService(StateStore store, RuleSet rules, TimeProvider clock, Func<IFileSystemAdapter> nativeFileSystem) : IDisposable
{
    private const string SettingsKey = "app";

    public static ArxService CreateDefault() => new(new StateStore(StateLocation()), RuleSet.LoadBundled(), TimeProvider.System, NativeFileSystem.Create);

    /// <summary>ARXCLEANER_STATE when set, otherwise the usual per-user, per-machine place.</summary>
    public static string StateLocation()
    {
        if (Environment.GetEnvironmentVariable("ARXCLEANER_STATE") is { Length: > 0 } custom) return custom;
        if (OperatingSystem.IsLinux())
        {
            var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (string.IsNullOrEmpty(state) || !Path.IsPathRooted(state))
                state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
            return Path.Combine(state, "arxcleaner");
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArxCleaner");
    }

    public string StateFolder => store.Folder;

    public RuleSet Rules => rules;

    public AppSettings Settings
    {
        get => store.GetSetting<AppSettings>(SettingsKey) ?? new AppSettings();
        set => store.SetSetting(SettingsKey, value);
    }

    public Policy DefaultPolicy(bool offline = false) => new() { RecentDays = Settings.RecentDays, Offline = offline };

    // Scanning

    public Task<ScanSession> ScanAsync(IReadOnlyList<string> roots, DuplicateOptions? duplicates = null, IProgress<ScanProgress>? progress = null, CancellationToken cancellation = default)
    {
        var fileSystem = nativeFileSystem();
        var options = new ScanOptions { Excluded = OwnState(fileSystem) };
        if (duplicates is not null)
        {
            options = options with
            {
                DuplicateReader = fileSystem as IContentReader ?? throw new PlatformNotSupportedException("Duplicate analysis is not available here."),
                DuplicateMinimumBytes = duplicates.MinimumBytes,
            };
        }

        return RunAsync(fileSystem, ScanSource.Local, roots, options, progress, cancellation);
    }

    private FileIdentity[] OwnState(IFileSystemAdapter fileSystem)
    {
        try { return [fileSystem.ResolveRoot(store.Folder).Identity]; }
        catch (UnsafeRootException) { return []; }
    }

    /// <summary>
    /// Runs the walk on one thread and the database on another, joined by a bounded queue. A slow disk or
    /// database therefore slows the scan down instead of filling memory.
    /// </summary>
    private async Task<ScanSession> RunAsync(IFileSystemAdapter fileSystem, ScanSource source, IReadOnlyList<string> roots, ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken cancellation)
    {
        var id = NewScanId();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var queue = Channel.CreateBounded<object>(new BoundedChannelOptions(4096) { SingleReader = true, SingleWriter = true });
        var walk = Task.Run(() =>
        {
            try
            {
                var session = new Scanner(fileSystem, rules, clock).Scan(id, source, roots, options, new QueueSink(queue.Writer, stop.Token), progress, stop.Token);
                queue.Writer.Complete();
                return session;
            }
            catch (Exception e)
            {
                queue.Writer.Complete(e);
                throw;
            }
        }, CancellationToken.None);

        // Everything below may block on SQLite, so keep it off the caller's thread.
        return await Task.Run(async () =>
        {
            try
            {
                using var writer = store.BeginScan(id, clock.GetUtcNow());
                await foreach (var item in queue.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    switch (item)
                    {
                        case DirectoryRow row: writer.Write(row); break;
                        case Finding finding: writer.Write(finding); break;
                        case ScanIssue issue: writer.Write(issue); break;
                    }
                }

                var session = await walk.ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                writer.Complete(session);
                var settings = Settings;
                store.ApplyRetention(settings.KeepScans, settings.KeepDays);
                return session;
            }
            catch (Exception e)
            {
                // Stop the walk before reporting, so no reader is left behind.
                await stop.CancelAsync().ConfigureAwait(false);
                try { await walk.ConfigureAwait(false); } catch (Exception) { /* e is the cause, or the same failure. */ }
                ExceptionDispatchInfo.Throw(e is ChannelClosedException { InnerException: { } inner } ? inner : e);
                throw;
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class QueueSink(ChannelWriter<object> writer, CancellationToken cancellation) : IScanSink
    {
        public void Directory(DirectoryRow row) => Put(row);
        public void Finding(Finding finding) => Put(finding);
        public void Issue(ScanIssue issue) => Put(issue);

        private void Put(object item)
        {
            if (!writer.TryWrite(item)) writer.WriteAsync(item, cancellation).AsTask().GetAwaiter().GetResult();
        }
    }

    private static string NewScanId() => "s-" + RandomNumberGenerator.GetHexString(8, lowercase: true);

    // Demonstration

    /// <summary>Scans an in-memory disk through the real scanner, rules and planner.</summary>
    public async Task<ScanSession> RunDemoAsync(DemoScenario scenario, IProgress<ScanProgress>? progress = null, CancellationToken cancellation = default)
    {
        var demo = DemoDisk.Create(scenario, clock.GetUtcNow());
        if (demo.PinnedPath is { } pinned) store.AddPin(new Pin(demo.PinnedVolumeKey!, pinned, clock.GetUtcNow()));
        return await RunAsync(demo.FileSystem, ScanSource.Demo, demo.Roots, new ScanOptions(), progress, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a few small files in a new private temporary folder, scans them with the native adapter,
    /// and removes that folder again. Shows that recognition works on a real disk.
    /// </summary>
    public async Task<ScanSession> RunRealFixtureAsync(CancellationToken cancellation = default)
    {
        using var workspace = DemoWorkspace.Create(clock.GetUtcNow());
        return await RunAsync(nativeFileSystem(), ScanSource.Demo, [workspace.Path], new ScanOptions { LargeFileBytes = 64 * ByteSize.KiB }, null, cancellation).ConfigureAwait(false);
    }

    // Reading results

    public IReadOnlyList<ScanListEntry> ListScans() => store.ListScans();

    public ScanSession GetScan(string id) => store.GetScan(id) ?? throw new NotFoundException("There is no scan with that ID. Run “arxcleaner history” to list scans.");

    public IReadOnlyList<Finding> GetFindings(string scanId) => store.GetFindings(scanId);

    public (IReadOnlyList<Finding> Items, long Total) QueryFindings(string scanId, FindingQuery query) => store.QueryFindings(scanId, query);

    public IReadOnlyList<DirectoryRow> GetFolders(string scanId, long parentId, string parentPath) => store.GetFolders(scanId, parentId, parentPath);

    public IReadOnlyList<ScanIssue> GetIssues(string scanId) => store.GetIssues(scanId);

    public static Volume ResolveVolume(ScanSession scan, string? idOrLabel)
    {
        if (idOrLabel is null)
        {
            return scan.Volumes.Count == 1 ? scan.Volumes[0]
                : throw new NotFoundException("This scan covers several drives. Choose one of: " + string.Join(", ", scan.Volumes.Select(v => v.Id)));
        }

        return scan.Volumes.FirstOrDefault(v => v.Id.Equals(idOrLabel, StringComparison.OrdinalIgnoreCase) || v.Label.Equals(idOrLabel, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotFoundException("That drive is not part of this scan. Choose one of: " + string.Join(", ", scan.Volumes.Select(v => v.Id)));
    }

    public Plan CreatePlan(string scanId, PlanRequest request) => Planner.Create(GetScan(scanId), store.GetFindings(scanId), store.GetPins(), request);

    public FindingExplanation Explain(string scanId, string findingId, Policy policy)
    {
        var scan = GetScan(scanId);
        var finding = store.GetFinding(scanId, findingId) ?? throw new NotFoundException("There is no finding with that ID in this scan.");
        var volume = scan.Volumes.Single(v => v.Id == finding.VolumeId);
        var codes = Eligibility.Evaluate(finding, volume, policy, store.GetPins(), scan.StartedAt);
        // The same reasons the planner would give for an item that cannot release anything by itself.
        if (codes.Count == 0 && finding.ExclusiveBytes == 0)
            codes = [finding.SharedFiles.Count > 0 ? ExclusionCode.SharedOutsideSelection : ExclusionCode.SpaceUnknown];
        return new FindingExplanation(finding, volume, Narrator.Describe(finding, scan.StartedAt), [.. codes.Select(c => Exclusions.Describe(c, finding, policy, scan.StartedAt))]);
    }

    public ScanComparison Compare(string beforeId, string afterId) =>
        Comparer.Compare(GetScan(beforeId), store.GetFindings(beforeId), GetScan(afterId), store.GetFindings(afterId));

    public RedactedReport CreateReport(string scanId) => RedactedReport.Create(GetScan(scanId), store.GetFindings(scanId), store.GetPins(), DefaultPolicy());

    // Protection and history

    public IReadOnlyList<Pin> GetPins() => store.GetPins();

    public void PinFinding(string scanId, string findingId)
    {
        var (finding, volume) = Locate(scanId, findingId);
        store.AddPin(new Pin(volume.Key, finding.Path, clock.GetUtcNow()));
    }

    /// <summary>Removes the pin set exactly on this finding. Returns false if a wider pin is what protects it.</summary>
    public bool UnpinFinding(string scanId, string findingId)
    {
        var (finding, volume) = Locate(scanId, findingId);
        return store.RemovePin(volume.Key, finding.Path);
    }

    public bool RemovePin(Pin pin) => store.RemovePin(pin.VolumeKey, pin.Path);

    private (Finding, Volume) Locate(string scanId, string findingId)
    {
        var scan = GetScan(scanId);
        var finding = store.GetFinding(scanId, findingId) ?? throw new NotFoundException("There is no finding with that ID in this scan.");
        return (finding, scan.Volumes.Single(v => v.Id == finding.VolumeId));
    }

    public void ClearHistory() => store.ClearHistory();

    public void Dispose() => store.Dispose();
}

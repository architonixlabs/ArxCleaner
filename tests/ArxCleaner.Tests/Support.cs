using System.Runtime.InteropServices;
using ArxCleaner.Application;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;

namespace ArxCleaner.Tests;

/// <summary>A disposable folder created by the test. The only place tests ever write.</summary>
public sealed class TempFolder : IDisposable
{
    // Canonical, because the macOS temporary folder is reached through a link.
    public string Path { get; } = NativeFileSystem.Create().ResolveRoot(Directory.CreateTempSubdirectory("arxcleaner-test-").FullName).Path;

    public string File(string relative, int bytes = 10, DateTimeOffset? modified = null) => File(relative, new byte[bytes], modified);

    public string File(string relative, byte[] content, DateTimeOffset? modified = null)
    {
        var file = In(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllBytes(file, content);
        if (modified is { } time) System.IO.File.SetLastWriteTimeUtc(file, time.UtcDateTime);
        return file;
    }

    public string In(string relative) => System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public sealed class RecordingSink : IScanSink
{
    public List<DirectoryRow> Directories { get; } = [];
    public List<Finding> Findings { get; } = [];
    public List<ScanIssue> Issues { get; } = [];
    void IScanSink.Directory(DirectoryRow row) => Directories.Add(row);
    void IScanSink.Finding(Finding finding) => Findings.Add(finding);
    void IScanSink.Issue(ScanIssue issue) => Issues.Add(issue);
}

public static class Make
{
    public static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Idle = Now.AddDays(-100);
    public static readonly RuleSet Rules = RuleSet.LoadBundled();

    public static Volume Volume(string id = "C", bool estimates = true, long? free = 10 * ByteSize.GiB) => new()
    {
        Id = id, Key = "test:" + id, Label = id + ":", FileSystem = "test", Kind = VolumeKind.Virtual, TotalBytes = 500 * ByteSize.GiB, FreeBytes = free, SupportsEstimates = estimates,
    };

    public static VirtualFileSystem Disk(bool estimates = true) => new VirtualFileSystem(StringComparison.Ordinal).AddVolume("/", Volume("/", estimates));

    public static (ScanSession Session, RecordingSink Sink) Scan(IFileSystemAdapter fs, params string[] roots) => Scan(fs, new ScanOptions(), roots);

    public static (ScanSession Session, RecordingSink Sink) Scan(IFileSystemAdapter fs, ScanOptions options, params string[] roots)
    {
        var sink = new RecordingSink();
        return (new Scanner(fs, Rules, new FixedClock(Now)).Scan("s-test", ScanSource.Local, roots, options, sink), sink);
    }

    public static ScanSession Session(params Volume[] volumes) => new()
    {
        Id = "s-test", StartedAt = Now, CompletedAt = Now, Source = ScanSource.Demo, Roots = ["/"], Volumes = volumes.Length == 0 ? [Volume()] : volumes, RuleSetVersion = "1.0.0",
    };

    public static Finding Finding(string id, long bytes, string volume = "C", Risk risk = Risk.Low, NetworkNeed network = NetworkNeed.None, string? path = null) => new()
    {
        Id = id, Category = FindingCategory.DotNetBuildOutput, VolumeId = volume, RootPath = "/w", Path = path ?? "/w/" + id, Disposition = Disposition.Eligible,
        Confidence = Confidence.High, Risk = risk, Recovery = RecoveryOption.Rebuildable, Network = network, LogicalBytes = bytes, AllocatedBytes = bytes, ExclusiveBytes = bytes,
        EstimateSource = "test", LastActivity = Idle, Reason = "r", Consequence = "c",
    };

    public static Plan Plan(IReadOnlyList<Finding> findings, long goal, GoalKind kind = GoalKind.FreeAdditional, Policy? policy = null, IReadOnlyCollection<Pin>? pins = null, ScanSession? session = null) =>
        Planner.Create(session ?? Session(), findings, pins ?? [], new PlanRequest { VolumeId = (session ?? Session()).Volumes[0].Id, Goal = new Goal(kind, goal), Policy = policy ?? new Policy() });

    public static IReadOnlyList<ExclusionCode> Codes(Finding finding, Volume? volume = null, Policy? policy = null, params Pin[] pins) =>
        Eligibility.Evaluate(finding, volume ?? Volume(finding.VolumeId), policy ?? new Policy(), pins, Now);
}

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>A service with its own private data folder.</summary>
public sealed class ServiceFixture : IDisposable
{
    private readonly TempFolder _folder = new();

    public string State => _folder.In("state");
    public ArxService Service { get; }

    public ServiceFixture() => Service = Create();

    public ArxService Create() => new(new StateStore(State), Make.Rules, TimeProvider.System, NativeFileSystem.Create);

    public void Dispose()
    {
        Service.Dispose();
        _folder.Dispose();
    }
}

internal static partial class NativeTestCalls
{
    public static void HardLink(string existing, string link)
    {
        var ok = OperatingSystem.IsWindows() ? CreateHardLink(link, existing, 0) : Link(existing, link) == 0;
        Assert.True(ok, "The test could not create a hard link.");
    }

    [DllImport("kernel32", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string link, string existing, nint security);

#pragma warning disable CA2101 // UTF-8 is what these functions expect.
    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link([MarshalAs(UnmanagedType.LPUTF8Str)] string existing, [MarshalAs(UnmanagedType.LPUTF8Str)] string link);
    [DllImport("libc", EntryPoint = "mkfifo")]
    public static extern int MakeFifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);
    [DllImport("libc", EntryPoint = "geteuid")]
    public static extern uint EffectiveUser();
#pragma warning restore CA2101
}

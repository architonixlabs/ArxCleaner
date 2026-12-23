using ArxCleaner.Core;
using ArxCleaner.FileSystem;

namespace ArxCleaner.Tests;

public class ScannerTests
{
    private static VirtualFileSystem Project(VirtualFileSystem? disk = null, DateTimeOffset? source = null, DateTimeOffset? output = null)
    {
        disk ??= Make.Disk();
        disk.AddFile("/w/app/app.csproj", 10, Make.Idle);
        disk.AddFile("/w/app/Program.cs", 10, source ?? Make.Idle);
        disk.AddFile("/w/app/bin/Release/app.dll", 1000, output ?? Make.Idle);
        return disk;
    }

    private static Finding Bin(RecordingSink sink) => sink.Findings.Single(f => f.Path == "/w/app/bin");

    [Fact]
    public void Idle_build_output_is_recognised_with_evidence()
    {
        var finding = Bin(Make.Scan(Project(), "/w").Sink);
        Assert.Equal(1000, finding.ExclusiveBytes);
        Assert.Equal("/w/app", finding.ProjectPath);
        Assert.Equal(["projectMarker", "location", "contents", "activity"], finding.Evidence.Select(e => e.Code));
        Assert.Empty(Make.Codes(finding, Make.Volume("/")));
    }

    [Fact]
    public void Recent_source_change_protects_old_output()
    {
        var finding = Bin(Make.Scan(Project(source: Make.Now.AddDays(-2)), "/w").Sink);
        Assert.Contains(ExclusionCode.RecentActivity, Make.Codes(finding, Make.Volume("/")));
    }

    [Fact]
    public void Unreadable_part_of_a_project_makes_activity_unverifiable()
    {
        var disk = Project();
        disk.AddDirectory("/w/app/private", failure: ScanIssueCode.AccessDenied);
        var (session, sink) = Make.Scan(disk, "/w");
        Assert.False(session.IsComplete);
        Assert.Contains(ExclusionCode.ActivityUnverifiable, Bin(sink).Protections);
    }

    [Fact]
    public void Unreadable_part_of_the_output_is_excluded()
    {
        var disk = Project();
        disk.AddDirectory("/w/app/bin/Release/locked", failure: ScanIssueCode.AccessDenied);
        Assert.Contains(ExclusionCode.IncompleteCoverage, Bin(Make.Scan(disk, "/w").Sink).Protections);
    }

    [Theory]
    [InlineData("data/customers.sqlite")]
    [InlineData("cert.PFX")]
    [InlineData(".env.local")]
    [InlineData("vendor/.git/HEAD")]
    [InlineData("weights.safetensors")]
    [InlineData("pytorch_model-00001.bin")]
    [InlineData("Handwritten.cs")]
    public void Protected_contents_protect_the_whole_folder(string inside)
    {
        var disk = Project();
        disk.AddFile("/w/app/bin/Release/" + inside, 10, Make.Idle);
        Assert.Contains(ExclusionCode.ContainsProtectedData, Bin(Make.Scan(disk, "/w").Sink).Protections);
    }

    [Fact]
    public void Links_mounts_and_cloud_folders_are_never_opened()
    {
        var disk = Project();
        disk.AddLink("/w/link");
        disk.AddDirectory("/w/mounted", EntryFlags.MountPoint);
        disk.AddDirectory("/w/online", EntryFlags.OnlineOnly);
        disk.AddDirectory("/w/synced", EntryFlags.CloudManaged);
        disk.AddFile("/w/online/child.txt", 10, Make.Idle);
        var (session, _) = Make.Scan(disk, "/w");
        Assert.DoesNotContain(disk.Opened, p => p is "/w/link" or "/w/mounted" or "/w/online" or "/w/synced");
        Assert.True(session.IsComplete); // left out on purpose, not failed
        Assert.Equal(1, session.Issues[ScanIssueCode.LinkSkipped]);
        Assert.Equal(1, session.Issues[ScanIssueCode.MountBoundary]);
        Assert.Equal(2, session.Issues[ScanIssueCode.CloudFolderSkipped]);
    }

    [Fact]
    public void Online_only_file_inside_output_protects_it_and_counts_zero()
    {
        var disk = Project();
        disk.AddFile("/w/app/bin/Release/big.dll", 50 * ByteSize.GiB, Make.Idle, allocated: 0, flags: EntryFlags.OnlineOnly);
        var finding = Bin(Make.Scan(disk, "/w").Sink);
        Assert.Contains(ExclusionCode.OnlineOnly, finding.Protections);
        Assert.Equal(1000, finding.ExclusiveBytes);
    }

    [Fact]
    public void Folder_replaced_after_listing_is_not_trusted()
    {
        var disk = Project();
        var swapping = new SwapOnOpen(disk, "/w/app", "/w/app/bin");
        var sink = new RecordingSink();
        var session = new Scanner(swapping, Make.Rules, new FixedClock(Make.Now)).Scan("s", ScanSource.Local, ["/w"], new ScanOptions(), sink);
        Assert.Equal(1, session.Issues[ScanIssueCode.IdentityChanged]);
        Assert.NotEmpty(Make.Codes(Bin(sink), Make.Volume("/")));
    }

    [Fact]
    public void Newer_time_on_the_file_itself_beats_the_folder_listing()
    {
        var finding = Bin(Make.Scan(new StaleListing(Project(output: Make.Now.AddDays(-1))), "/w").Sink);
        Assert.Contains(ExclusionCode.RecentActivity, Make.Codes(finding, Make.Volume("/")));
    }

    /// <summary>Behaves like NTFS, which updates the times in a folder listing lazily and never lists link counts.</summary>
    private sealed class StaleListing(VirtualFileSystem inner) : IFileSystemAdapter
    {
        public StringComparison NameComparison => inner.NameComparison;
        public ScanRoot ResolveRoot(string path) => inner.ResolveRoot(path);
        public FileEntry Inspect(string path, FileIdentity expected) => inner.Inspect(path, expected);
        public DirectoryCursor OpenDirectory(string path, FileIdentity expected) => new Cursor(inner.OpenDirectory(path, expected));

        private sealed class Cursor(DirectoryCursor inner) : DirectoryCursor
        {
            public override bool TryRead(out FileEntry entry, out ScanIssue? issue)
            {
                var more = inner.TryRead(out entry, out issue);
                entry = entry with { Modified = Make.Idle, LinkCount = entry.Kind == EntryKind.File ? null : entry.LinkCount };
                return more;
            }

            protected override void Dispose(bool disposing) => inner.Dispose();
        }
    }

    /// <summary>Lists <paramref name="when"/> normally, then swaps <paramref name="target"/> before it is entered.</summary>
    private sealed class SwapOnOpen(VirtualFileSystem inner, string when, string target) : IFileSystemAdapter
    {
        public StringComparison NameComparison => inner.NameComparison;
        public ScanRoot ResolveRoot(string path) => inner.ResolveRoot(path);
        public FileEntry Inspect(string path, FileIdentity expected) => inner.Inspect(path, expected);
        public DirectoryCursor OpenDirectory(string path, FileIdentity expected)
        {
            var cursor = inner.OpenDirectory(path, expected);
            if (path == when) inner.Replace(target);
            return cursor;
        }
    }

    [Fact]
    public void Hard_links_inside_count_once_and_links_outside_count_zero()
    {
        var disk = Project();
        var inside = disk.AddFile("/w/app/bin/Release/a.bin", 500, Make.Idle, links: 2);
        disk.AddFile("/w/app/bin/Release/b.bin", 500, Make.Idle, links: 2, identity: inside);
        disk.AddFile("/w/app/bin/Release/c.bin", 700, Make.Idle, links: 2);
        var (session, sink) = Make.Scan(disk, "/w");
        var finding = Bin(sink);
        Assert.Equal(1500, finding.ExclusiveBytes);
        Assert.Equal(700, finding.UncertainBytes);
        Assert.Single(finding.SharedFiles);
        Assert.Equal(20 + 1000 + 500 + 700, session.LogicalBytes);
    }

    [Theory]
    [InlineData(true, EntryFlags.AllocationUnreliable)]
    [InlineData(false, EntryFlags.None)]
    public void Unreliable_allocation_counts_zero(bool supported, EntryFlags flags)
    {
        var disk = Make.Disk(supported);
        disk.AddFile("/w/app/app.csproj", 10, Make.Idle);
        disk.AddFile("/w/app/bin/Release/app.dll", 1000, Make.Idle, flags: flags);
        var finding = Bin(Make.Scan(disk, "/w").Sink);
        Assert.Equal(0, finding.ExclusiveBytes);
        Assert.Equal(1000, finding.UncertainBytes);
        Assert.Null(finding.AllocatedBytes);
    }

    [Fact]
    public void Overlapping_roots_are_scanned_once()
    {
        var (session, sink) = Make.Scan(Project(), "/w/app", "/w", "/w");
        Assert.Equal(["/w"], session.Roots);
        Assert.Equal(3, session.Files);
        Assert.Single(sink.Findings);
    }

    [Fact]
    public void Projects_inside_a_folder_named_temp_are_still_recognised()
    {
        var disk = Make.Disk();
        disk.AddFile("/w/temp/app/app.csproj", 10, Make.Idle);
        disk.AddFile("/w/temp/app/bin/Debug/a.dll", 100, Make.Idle);
        var findings = Make.Scan(disk, "/w").Sink.Findings;
        Assert.Contains(findings, f => f is { Path: "/w/temp", Disposition: Disposition.ReviewOnly });
        Assert.Contains(findings, f => f is { Path: "/w/temp/app/bin", Disposition: Disposition.Eligible });
    }

    [Fact]
    public void Very_deep_trees_do_not_overflow()
    {
        var disk = Make.Disk();
        disk.AddFile("/w/" + string.Concat(Enumerable.Repeat("d/", 1500)) + "leaf.txt", 5, Make.Idle);
        var (session, sink) = Make.Scan(disk, "/w");
        Assert.Equal(1501, session.Directories);
        Assert.Equal(5, sink.Directories.Single(d => d.ParentId == 0).LogicalBytes);
    }

    [Fact]
    public void Lists_are_bounded_and_say_so()
    {
        var disk = Make.Disk();
        for (var i = 0; i < 30; i++) disk.AddFile($"/w/{i:00}.bin", ByteSize.GiB + i, Make.Now);
        var (session, sink) = Make.Scan(disk, new ScanOptions { ListLimit = 10 }, "/w");
        Assert.Equal(Enumerable.Range(20, 10).Reverse().Select(i => $"/w/{i:00}.bin"), sink.Findings.Select(f => f.Path));
        Assert.Equal(["large files"], session.TruncatedLists);
    }

    [Fact]
    public void Own_data_folder_is_not_entered()
    {
        var disk = Project();
        disk.AddDirectory("/w/state");
        var identity = disk.ResolveRoot("/w/state").Identity;
        var (session, _) = Make.Scan(disk, new ScanOptions { Excluded = [identity] }, "/w");
        Assert.DoesNotContain("/w/state", disk.Opened);
        Assert.Equal(1, session.Issues[ScanIssueCode.OwnStateSkipped]);
    }

    [Fact]
    public void Scan_can_be_cancelled()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            new Scanner(Project(), Make.Rules, TimeProvider.System).Scan("s", ScanSource.Local, ["/w"], new ScanOptions(), new RecordingSink(), null, stop.Token));
    }

    [Fact]
    public void Results_are_identical_every_time()
    {
        static string Run() => System.Text.Json.JsonSerializer.Serialize(Make.Scan(Project(), "/w").Sink.Findings);
        Assert.Equal(Run(), Run());
    }
}

public class WindowsClassificationTests
{
    [Theory]
    [InlineData(0x10u, 0u, EntryKind.Directory, EntryFlags.None)]
    [InlineData(0x20u, 0u, EntryKind.File, EntryFlags.None)]
    [InlineData(0x410u, 0xA0000003u, EntryKind.Link, EntryFlags.None)]      // junction
    [InlineData(0x420u, 0xA000000Cu, EntryKind.Link, EntryFlags.None)]      // symbolic link
    [InlineData(0x420u, 0x80000013u, EntryKind.Link, EntryFlags.None)]      // unknown to us, so left alone
    [InlineData(0x420u, 0x9000601Au, EntryKind.File, EntryFlags.CloudManaged)]
    [InlineData(0x400020u, 0u, EntryKind.File, EntryFlags.CloudManaged | EntryFlags.OnlineOnly)]
    [InlineData(0x1020u, 0u, EntryKind.File, EntryFlags.CloudManaged | EntryFlags.OnlineOnly)]
    [InlineData(0x820u, 0u, EntryKind.File, EntryFlags.AllocationUnreliable)]
    [InlineData(0x220u, 0u, EntryKind.File, EntryFlags.AllocationUnreliable)]
    public void Attributes_map_to_safe_treatment(uint attributes, uint tag, EntryKind kind, EntryFlags flags)
    {
#pragma warning disable CA1416 // Pure bit logic with no operating system calls.
        Assert.Equal((kind, flags), WindowsFileSystem.Classify(attributes, tag));
#pragma warning restore CA1416
    }
}

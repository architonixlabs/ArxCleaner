using System.Security.Cryptography;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;

namespace ArxCleaner.Tests;

/// <summary>Runs against the real file system of whichever OS the tests run on.</summary>
public sealed class NativeFileSystemTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly IFileSystemAdapter _fs = NativeFileSystem.Create();

    public void Dispose() => _temp.Dispose();

    private (ScanSession Session, RecordingSink Sink) Scan(ScanOptions? options = null) => Make.Scan(_fs, options ?? new ScanOptions(), _temp.Path);

    private FileEntry Entry(string relative)
    {
        var parent = _fs.ResolveRoot(System.IO.Path.GetDirectoryName(_temp.In(relative))!);
        using var cursor = _fs.OpenDirectory(parent.Path, parent.Identity);
        while (cursor.TryRead(out var entry, out _))
            if (entry.Name == System.IO.Path.GetFileName(relative)) return entry;
        throw new InvalidOperationException("Not found");
    }

    [Fact]
    public void Reads_sizes_dates_and_unusual_names()
    {
        string[] names = ["ଓଡ଼ିଆ/ଚିଠି.txt", "emoji 😀.txt", "spaces  and.dots...txt", "'quote' & %percent%.txt"];
        foreach (var name in names) _temp.File(name, 5000, Make.Idle);
        var (session, sink) = Scan(new ScanOptions { LargeFileBytes = 1000 });
        Assert.True(session.IsComplete);
        Assert.Equal(names.Select(_temp.In).Order(StringComparer.Ordinal), sink.Findings.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.All(sink.Findings, f =>
        {
            Assert.Equal(5000, f.LogicalBytes);
            Assert.True(f.AllocatedBytes > 0);
            Assert.Equal(Make.Idle, f.LastActivity!.Value, TimeSpan.FromSeconds(2));
        });
    }

    [Fact]
    public void Hard_links_have_one_identity_and_a_link_count()
    {
        var original = _temp.File("inside/a.bin", 5000);
        NativeTestCalls.HardLink(original, _temp.In("b.bin"));
        var (a, b) = (Entry("inside/a.bin"), Entry("b.bin"));
        Assert.Equal(a.Identity, b.Identity);
        Assert.Equal(2, _fs.Inspect(original, a.Identity!.Value).LinkCount);
    }

    [Fact]
    public void Build_output_sharing_data_with_outside_is_worth_nothing()
    {
        _temp.File("app/app.csproj", 10, Make.Idle);
        var original = _temp.File("app/bin/Release/data.bin", 50_000, Make.Idle);
        NativeTestCalls.HardLink(original, _temp.In("elsewhere.bin"));
        var finding = Scan().Sink.Findings.Single(f => f.Category == FindingCategory.DotNetBuildOutput);
        Assert.Equal(0, finding.ExclusiveBytes);
        Assert.True(finding.UncertainBytes >= 50_000);
    }

    [Fact]
    public void Links_to_folders_are_not_followed()
    {
        using var outside = new TempFolder();
        outside.File("secret.txt", 9999);
        try { Directory.CreateSymbolicLink(_temp.In("link"), outside.Path); }
        catch (IOException) when (OperatingSystem.IsWindows()) { Assert.Skip("Creating links needs Developer Mode on this Windows computer."); }
        _temp.File("own.txt", 10);
        var (session, _) = Scan();
        Assert.Equal(1, session.Files);
        Assert.Equal(1, session.Issues[ScanIssueCode.LinkSkipped]);
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(_temp.In("link")));
        // Opening the link as if it were the folder it replaced must fail as well.
        Assert.Throws<FileSystemAccessException>(() => _fs.OpenDirectory(_temp.In("link"), _fs.ResolveRoot(outside.Path).Identity));
    }

    [Fact]
    public void Replaced_folders_and_files_are_detected()
    {
        _temp.File("d/x.txt");
        var expected = _fs.ResolveRoot(_temp.In("d")).Identity;
        Directory.Move(_temp.In("d"), _temp.In("moved"));
        _temp.File("d/x.txt");
        Assert.Equal(ScanIssueCode.IdentityChanged, Assert.Throws<FileSystemAccessException>(() => _fs.OpenDirectory(_temp.In("d"), expected)).Code);

        var file = Entry("d/x.txt").Identity!.Value;
        var other = Entry("moved/x.txt").Identity!.Value;
        using (((IContentReader)_fs).OpenRead(_temp.In("d/x.txt"), file)) { }
        Assert.Equal(ScanIssueCode.IdentityChanged, Assert.Throws<FileSystemAccessException>(() => ((IContentReader)_fs).OpenRead(_temp.In("d/x.txt"), other)).Code);
    }

    [Fact]
    public void Missing_files_and_non_folders_are_refused_as_roots()
    {
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(_temp.In("nope")));
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(_temp.File("file.txt")));
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(""));
        if (!OperatingSystem.IsWindows()) return;
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(@"\\.\PhysicalDrive0"));
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(@"\\?\" + _temp.Path));
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot(@"\\localhost\share"));
    }

    [Fact]
    public void System_folders_are_refused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot("/proc"));
        Assert.Throws<UnsafeRootException>(() => _fs.ResolveRoot("/sys"));
    }

    [Fact]
    public void Paths_longer_than_260_characters_work()
    {
        var deep = string.Join('/', Enumerable.Repeat("a-rather-long-folder-name-for-this-test", 12)) + "/leaf.txt";
        _temp.File(deep, 5000);
        var (session, _) = Scan();
        Assert.Equal(1, session.Files);
        Assert.True(session.IsComplete);
    }

    [Fact]
    public void Names_differing_only_in_case_stay_separate_where_the_disk_allows_it()
    {
        _temp.File("Bin/one.txt", 100);
        _temp.File("bin/two.txt", 200);
        Assert.SkipUnless(Directory.GetDirectories(_temp.Path).Length == 2, "This disk ignores case.");
        Assert.Equal(["Bin", "bin"], Scan().Sink.Directories.Where(d => d.Depth == 1).Select(d => d.Name));
    }

    [Fact]
    public void Unreadable_folders_are_reported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix permissions");
        Assert.SkipWhen(NativeTestCalls.EffectiveUser() == 0, "root can read everything");
#pragma warning disable CA1416
        _temp.File("locked/x.txt");
        File.SetUnixFileMode(_temp.In("locked"), UnixFileMode.None);
        try
        {
            var (session, _) = Scan();
            Assert.False(session.IsComplete);
            Assert.Equal(1, session.Issues[ScanIssueCode.AccessDenied]);
        }
        finally { File.SetUnixFileMode(_temp.In("locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
#pragma warning restore CA1416
    }

    [Fact]
    public void Files_locked_by_other_programs_can_still_be_measured()
    {
        var path = _temp.File("app/bin/Debug/locked.dll", 5000, Make.Idle);
        _temp.File("app/app.csproj", 10, Make.Idle);
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (session, sink) = Scan();
        Assert.True(session.IsComplete);
        Assert.Equal(5000, sink.Findings.Single(f => f.Category == FindingCategory.DotNetBuildOutput).LogicalBytes);
    }

    [Fact]
    public void Pipes_do_not_block_the_scan()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only");
        Assert.Equal(0, NativeTestCalls.MakeFifo(_temp.In("pipe"), 0x180));
        Assert.Equal(1, Scan().Session.Issues[ScanIssueCode.SpecialFile]);
    }

    [Fact]
    public void Names_that_are_not_valid_text_are_reported_not_guessed()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux allows arbitrary bytes in names.");
        // .NET can neither create nor delete such a name, so a shell does both, inside the test folder only.
        Shell("touch \"$(printf 'bad\\377name')\"");
        var (session, _) = Scan();
        Shell("rm \"$(printf 'bad\\377name')\"");
        Assert.Equal(1, session.Issues[ScanIssueCode.UnrepresentableName]);
        Assert.False(session.IsComplete);

        void Shell(string command)
        {
            using var shell = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/sh", ["-c", command]) { WorkingDirectory = _temp.Path })!;
            shell.WaitForExit();
            Assert.Equal(0, shell.ExitCode);
        }
    }

    [Fact]
    public void Sparse_files_never_count_for_more_than_they_use()
    {
        var path = _temp.File("app/bin/Debug/sparse.bin", 1, Make.Idle);
        _temp.File("app/app.csproj", 10, Make.Idle);
        using (var stream = new FileStream(path, FileMode.Open)) stream.SetLength(64 * ByteSize.MiB);
        File.SetLastWriteTimeUtc(path, Make.Idle.UtcDateTime);
        var finding = Scan().Sink.Findings.Single(f => f.Category == FindingCategory.DotNetBuildOutput);
        Assert.Equal(64 * ByteSize.MiB, finding.LogicalBytes);
        // NTFS allocates the whole range unless a program asks for a sparse file.
        if (OperatingSystem.IsLinux()) Assert.InRange(finding.ExclusiveBytes, 0, ByteSize.MiB);
    }

    [Fact]
    public void Large_directories_are_listed_completely()
    {
        for (var i = 0; i < 3000; i++) File.WriteAllBytes(_temp.In($"file-with-a-longer-name-{i:0000}.txt"), []);
        Assert.Equal(3000, Scan().Session.Files);
    }

    [Fact]
    public void Scanning_changes_nothing()
    {
        _temp.File("app/app.csproj", 10, Make.Idle);
        _temp.File("app/bin/Release/a.dll", 5000, Make.Idle);
        _temp.File("same1.bin", new byte[20_000], Make.Idle);
        _temp.File("same2.bin", new byte[20_000], Make.Idle);
        // NTFS updates the times in a folder listing lazily, so ask each file and folder directly.
        static string Describe(FileSystemInfo i)
        {
            i.Refresh();
            return $"{i.FullName}|{i.LastWriteTimeUtc.Ticks}|{i.CreationTimeUtc.Ticks}|{i.Attributes}|{(i is FileInfo f ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f.FullName))) : "")}";
        }

        string Snapshot() => string.Join('\n', new DirectoryInfo(_temp.Path).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .OrderBy(i => i.FullName, StringComparer.Ordinal)
            .Select(Describe));
        var before = Snapshot();
        Scan();
        Scan(new ScanOptions { DuplicateReader = (IContentReader)_fs, DuplicateMinimumBytes = 1 });
        Assert.Equal(before, Snapshot());
    }
}

public sealed class DuplicateTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly IFileSystemAdapter _fs = NativeFileSystem.Create();

    public void Dispose() => _temp.Dispose();

    private (ScanSession Session, List<Finding> Groups) Scan(IContentReader? reader = null)
    {
        var (session, sink) = Make.Scan(_fs, new ScanOptions { DuplicateReader = reader ?? (IContentReader)_fs, DuplicateMinimumBytes = 1000 }, _temp.Path);
        return (session, sink.Findings.Where(f => f.Category == FindingCategory.ExactDuplicates).ToList());
    }

    private static byte[] Bytes(int length, byte last)
    {
        var bytes = new byte[length];
        new Random(1).NextBytes(bytes);
        bytes[^1] = last;
        return bytes;
    }

    [Fact]
    public void Finds_only_identical_files_and_never_proposes_them()
    {
        _temp.File("a.bin", Bytes(300_000, 1));
        _temp.File("sub/b.bin", Bytes(300_000, 1));
        _temp.File("c.bin", Bytes(300_000, 2)); // same size, last byte differs
        _temp.File("small1", 10);
        _temp.File("small2", 10);
        var group = Assert.Single(Scan().Groups);
        Assert.Equal([_temp.In("a.bin"), _temp.In("sub/b.bin")], group.Evidence.Where(e => e.Code == "copy").Select(e => e.Detail));
        Assert.Contains(ExclusionCode.ReviewOnly, Make.Codes(group, Make.Volume(group.VolumeId)));
        Assert.Equal(0, group.ExclusiveBytes);
    }

    [Fact]
    public void Two_names_for_one_file_are_not_duplicates()
    {
        NativeTestCalls.HardLink(_temp.File("a.bin", 5000), _temp.In("b.bin"));
        Assert.Empty(Scan().Groups);
    }

    [Fact]
    public void Files_changed_during_analysis_are_dropped()
    {
        _temp.File("a.bin", 5000);
        var b = _temp.File("b.bin", 5000);
        var opened = 0;
        var reader = new HookedReader((IContentReader)_fs, path =>
        {
            // By the third open both hashes are known. Change the file before the direct comparison finishes.
            if (++opened == 4) File.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddHours(1));
        });
        var (session, groups) = Scan(reader);
        Assert.Empty(groups);
        Assert.Equal(1, session.Issues[ScanIssueCode.IdentityChanged]);
    }

    private sealed class HookedReader(IContentReader inner, Action<string> onOpen) : IContentReader
    {
        public Stream OpenRead(string path, FileIdentity expected)
        {
            onOpen(path);
            return inner.OpenRead(path, expected);
        }
    }
}

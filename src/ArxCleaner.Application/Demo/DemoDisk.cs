using ArxCleaner.Core;
using ArxCleaner.FileSystem;

namespace ArxCleaner.Application.Demo;

public enum DemoScenario
{
    /// <summary>The acceptance scenario: 12 + 8 GiB eligible on C, everything else protected.</summary>
    Developer,
    AllProtected,
    Empty,
}

/// <summary>Fictional disks described by metadata alone. No file of these sizes is ever created.</summary>
public sealed record DemoDisk(VirtualFileSystem FileSystem, IReadOnlyList<string> Roots, string? PinnedVolumeKey, string? PinnedPath)
{
    private const long GiB = ByteSize.GiB;
    private const string PinnedModel = @"C:\Models\assistant-32b.gguf";

    public static DemoDisk Create(DemoScenario scenario, DateTimeOffset now)
    {
        var disk = new VirtualFileSystem()
            .AddVolume(@"C:\", Drive("C", total: 476 * GiB, free: 12 * GiB))
            .AddVolume(@"D:\", Drive("D", total: 931 * GiB, free: 210 * GiB));
        switch (scenario)
        {
            case DemoScenario.Empty:
                disk.AddDirectory(@"C:\Projects");
                return new DemoDisk(disk, [@"C:\Projects"], null, null);

            case DemoScenario.AllProtected:
                ActiveWorkspace(disk, now);
                Model(disk, now);
                OfflinePackages(disk, now);
                return new DemoDisk(disk, [@"C:\"], "demo:C", PinnedModel);

            case DemoScenario.Developer:
                // 12 GiB: build cache of a finished Angular project.
                disk.AddFile(@"C:\Projects\OldStorefront\angular.json", 4_096, now.AddDays(-143));
                disk.AddFile(@"C:\Projects\OldStorefront\src\main.ts", 1_024, now.AddDays(-143));
                Fill(disk, @"C:\Projects\OldStorefront\.angular\cache\20.3.4\storefront\pack-", ".bin", 12 * GiB, 48, now.AddDays(-143));

                // 8 GiB: build output of a finished .NET project.
                disk.AddFile(@"C:\Projects\ReportEngine\ReportEngine.csproj", 2_048, now.AddDays(-92));
                disk.AddFile(@"C:\Projects\ReportEngine\Program.cs", 6_000, now.AddDays(-92));
                Fill(disk, @"C:\Projects\ReportEngine\bin\Release\net10.0\ReportEngine.Part", ".dll", 8 * GiB, 32, now.AddDays(-91));

                ActiveWorkspace(disk, now);
                Model(disk, now);
                OfflinePackages(disk, now);

                // One 4 GiB file with two names. The second name is outside the scanned folders.
                disk.AddFile(@"C:\Projects\LinkedTool\LinkedTool.csproj", 2_048, now.AddDays(-200));
                var shared = disk.AddFile(@"C:\Projects\LinkedTool\bin\Release\reference-data.bin", 4 * GiB, now.AddDays(-200), links: 2);
                disk.AddFile(@"C:\Shared\reference-data.bin", 4 * GiB, now.AddDays(-200), links: 2, identity: shared);

                disk.AddFile(@"C:\Users\demo\OneDrive\Family archive.zip", 50 * GiB, now.AddDays(-600), allocated: 0, flags: EntryFlags.OnlineOnly | EntryFlags.CloudManaged);
                disk.AddFile(@"C:\Users\demo\Videos\Holiday 2019.mp4", 3 * GiB, now.AddDays(-2_300));
                disk.AddFile(@"C:\Users\demo\Documents\ଚିଠି ଓ ହିସାବ.pdf", 18 * ByteSize.MiB, now.AddDays(-800));
                disk.AddFile(@"C:\Users\demo\temp\scratch.dat", 700 * ByteSize.MiB, now.AddDays(-400));
                disk.AddDirectory(@"C:\Users\demo\New folder");
                disk.AddLink(@"C:\Users\demo\Application Data");

                // 30 GiB on the other drive, which cannot help a goal on C.
                disk.AddFile(@"D:\Archive\Dashboard\angular.json", 4_096, now.AddDays(-310));
                Fill(disk, @"D:\Archive\Dashboard\.angular\cache\19.2.7\dashboard\pack-", ".bin", 30 * GiB, 60, now.AddDays(-310));
                return new DemoDisk(disk, [@"C:\Projects", @"C:\Models", @"C:\Users", @"D:\Archive"], "demo:C", PinnedModel);

            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }
    }

    private static Volume Drive(string letter, long total, long free) => new()
    {
        Id = letter,
        // A separate key space, so a demo pin can never apply to a real drive.
        Key = "demo:" + letter,
        Label = letter + ":",
        FileSystem = "NTFS (simulated)",
        Kind = VolumeKind.Virtual,
        TotalBytes = total,
        FreeBytes = free,
        SupportsEstimates = true,
    };

    private static void ActiveWorkspace(VirtualFileSystem disk, DateTimeOffset now)
    {
        disk.AddFile(@"C:\Projects\ClinicPortal\angular.json", 4_096, now.AddDays(-60));
        disk.AddFile(@"C:\Projects\ClinicPortal\src\app.ts", 2_048, now.AddHours(-3));
        disk.AddFile(@"C:\Projects\ClinicPortal\node_modules\.package-lock.json", 900_000, now.AddDays(-20), allocated: 0);
        Fill(disk, @"C:\Projects\ClinicPortal\node_modules\@angular\part-", ".js", 14 * GiB, 56, now.AddDays(-20));
    }

    private static void Model(VirtualFileSystem disk, DateTimeOffset now) =>
        disk.AddFile(PinnedModel, 22 * GiB, now.AddDays(-75));

    private static void OfflinePackages(VirtualFileSystem disk, DateTimeOffset now) =>
        Fill(disk, @"C:\Users\demo\.nuget\packages\package-", ".nupkg", 6 * GiB, 24, now.AddDays(-45));

    /// <summary>Adds files of equal size that add up to exactly <paramref name="total"/>.</summary>
    private static void Fill(VirtualFileSystem disk, string prefix, string suffix, long total, int count, DateTimeOffset modified)
    {
        for (var i = 0; i < count; i++) disk.AddFile($"{prefix}{i:00}{suffix}", total / count + (i < total % count ? 1 : 0), modified);
    }
}

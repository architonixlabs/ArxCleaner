// Usage: create <new-folder> <files>   Builds a synthetic tree. Refuses an existing folder.
//        scan <folder>                 Scans it into a temporary data folder and prints one JSON line.
// Run "scan" in its own process so peak memory excludes tree creation. See docs/performance.md.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using ArxCleaner.Application;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;

switch (args)
{
    case ["create", var folder, var count]:
        Create(folder, int.Parse(count, CultureInfo.InvariantCulture));
        return 0;
    case ["scan", var folder]:
        await ScanAsync(folder);
        return 0;
    default:
        await Console.Error.WriteLineAsync("Usage: create <new-folder> <files> | scan <folder>");
        return 2;
}

static void Create(string folder, int count)
{
    if (Path.Exists(folder)) throw new InvalidOperationException("Choose a folder that does not exist yet.");
    var idle = DateTime.UtcNow.AddDays(-200);
    var content = new byte[512];
    // Mix: 200 files a project, of which 60% are packages, 20% build output and 20% source.
    Parallel.For(0, (count + 199) / 200, new ParallelOptions { MaxDegreeOfParallelism = 4 }, project =>
    {
        var root = Path.Combine(folder, $"group-{project % 50:00}", $"project-{project:00000}");
        for (var i = 0; i < 200 && project * 200 + i < count; i++)
        {
            var relative = i switch
            {
                0 => "app.csproj",
                1 => "angular.json",
                < 40 => $"src/area-{i % 5}/file-{i}.cs",
                < 80 => $"bin/Release/net10.0/library-{i}.dll",
                80 => "node_modules/.package-lock.json",
                _ => $"node_modules/package-{i % 24}/lib/file-{i}.js",
            };
            var file = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
            File.SetLastWriteTimeUtc(file, idle);
        }
    });
}

static async Task ScanAsync(string folder)
{
    var state = Directory.CreateTempSubdirectory("arxcleaner-bench-");
    try
    {
        using var service = new ArxService(new StateStore(state.FullName), RuleSet.LoadBundled(), TimeProvider.System, NativeFileSystem.Create);
        var process = Process.GetCurrentProcess();
        var (readBefore, _) = Io();
        var cpuBefore = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        var first = new FirstReport(clock);
        var scan = await service.ScanAsync([folder], progress: first);
        var elapsed = clock.Elapsed;
        process.Refresh();
        var cpu = process.TotalProcessorTime - cpuBefore;
        var (readAfter, _) = Io();
        var peak = OperatingSystem.IsMacOS() ? process.WorkingSet64 : process.PeakWorkingSet64;

        clock.Restart();
        service.CreatePlan(scan.Id, new PlanRequest { VolumeId = scan.Volumes[0].Id, Goal = new Goal(GoalKind.FreeAdditional, 10 * ByteSize.MiB) });
        var plan = clock.Elapsed;

        // Cancel once the walk is known to be running, then time until every thread and row is gone.
        using var stop = new CancellationTokenSource();
        var running = new TaskCompletionSource();
        var cancelled = service.ScanAsync([folder], progress: new Signal(running), cancellation: stop.Token);
        await Task.WhenAny(running.Task, cancelled);
        clock.Restart();
        await stop.CancelAsync();
        double? latency = null;
        try { await cancelled; } catch (OperationCanceledException) { latency = clock.Elapsed.TotalMilliseconds; }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            os = RuntimeInformation.OSDescription, arch = RuntimeInformation.OSArchitecture.ToString(), processors = Environment.ProcessorCount, fileSystem = scan.Volumes[0].FileSystem,
            files = scan.Files, folders = scan.Directories, complete = scan.IsComplete,
            scanMs = Math.Round(elapsed.TotalMilliseconds), firstProgressMs = first.Milliseconds, cpuMs = Math.Round(cpu.TotalMilliseconds), peakMiB = peak / 1048576,
            diskReadMiB = readAfter is null ? null : (double?)Math.Round((readAfter.Value - readBefore!.Value) / 1048576.0, 1),
            planMs = Math.Round(plan.TotalMilliseconds), cancelMs = latency is null ? null : (double?)Math.Round(latency.Value, 1),
            databaseMiB = Math.Round(new DirectoryInfo(state.FullName).EnumerateFiles().Sum(f => f.Length) / 1048576.0, 1),
        }));
    }
    finally { state.Delete(recursive: true); }
}

// Bytes actually fetched from storage by this process. Only Linux reports this without extra tools.
static (long? Read, long? Written) Io()
{
    if (!OperatingSystem.IsLinux()) return (null, null);
    var values = File.ReadLines("/proc/self/io").Select(l => l.Split(": ")).ToDictionary(p => p[0], p => long.Parse(p[1], CultureInfo.InvariantCulture));
    return (values["read_bytes"], values["write_bytes"]);
}

internal sealed class FirstReport(Stopwatch clock) : IProgress<ScanProgress>
{
    public double? Milliseconds { get; private set; }
    public void Report(ScanProgress value) => Milliseconds ??= Math.Round(clock.Elapsed.TotalMilliseconds, 1);
}

internal sealed class Signal(TaskCompletionSource source) : IProgress<ScanProgress>
{
    public void Report(ScanProgress value) => source.TrySetResult();
}

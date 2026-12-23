using System.Text.Json;
using ArxCleaner.Application;
using ArxCleaner.Application.Demo;
using ArxCleaner.Cli;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;
using Microsoft.Data.Sqlite;

namespace ArxCleaner.Tests;

/// <summary>The required acceptance scenario, through storage and the shared service.</summary>
public sealed class AcceptanceTests : IDisposable
{
    private const long GiB = ByteSize.GiB;
    private readonly ServiceFixture _fixture = new();
    private ArxService Service => _fixture.Service;

    public void Dispose() => _fixture.Dispose();

    private static PlanRequest On(string volume, GoalKind kind, long bytes) => new() { VolumeId = volume, Goal = new Goal(kind, bytes) };

    [Fact]
    public async Task Twenty_more_is_exactly_twelve_plus_eight()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        var plan = Service.CreatePlan(scan.Id, On("C", GoalKind.FreeAdditional, 20 * GiB));
        Assert.All(plan.Proposals, p =>
        {
            Assert.Equal([12 * GiB, 8 * GiB], p.Items.Select(i => i.PotentialBytes));
            Assert.All(p.Items, i => Assert.Equal(NetworkNeed.None, i.Network));
            Assert.Equal(20 * GiB, p.PotentialBytes);
            Assert.Equal(0, p.ShortfallBytes);
        });
        Assert.Equal(0, plan.ActuallyFreedBytes);
        Assert.Equal(0, plan.SameVolumeStagingReleasesBytes);
        Assert.True(plan.IsSimulation);
    }

    [Fact]
    public async Task Twenty_five_more_is_five_short()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        Assert.All(Service.CreatePlan(scan.Id, On("C", GoalKind.FreeAdditional, 25 * GiB)).Proposals, p => Assert.Equal((20 * GiB, 5 * GiB), (p.PotentialBytes, p.ShortfallBytes)));
    }

    [Fact]
    public async Task Twenty_free_in_total_needs_only_the_eight()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        Assert.All(Service.CreatePlan(scan.Id, On("C", GoalKind.ReachFree, 20 * GiB)).Proposals, p => Assert.Equal([8 * GiB], p.Items.Select(i => i.PotentialBytes)));
    }

    [Fact]
    public async Task Every_other_group_is_left_out_for_the_right_reason()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        var plan = Service.CreatePlan(scan.Id, On("C", GoalKind.FreeAdditional, 20 * GiB));
        void Expect(string path, long bytes, ExclusionCode code)
        {
            var item = plan.Excluded.Single(e => e.Path == path);
            Assert.Equal(bytes, item.LogicalBytes, 1_000_000d);
            Assert.Contains(item.Reasons, r => r.Code == code);
        }

        Expect(@"C:\Projects\ClinicPortal\node_modules", 14 * GiB, ExclusionCode.RecentActivity);
        Expect(@"C:\Models\assistant-32b.gguf", 22 * GiB, ExclusionCode.Pinned);
        Expect(@"C:\Users\demo\.nuget\packages", 6 * GiB, ExclusionCode.NeededOffline);
        Expect(@"C:\Projects\LinkedTool\bin", 4 * GiB, ExclusionCode.SharedOutsideSelection);
        Expect(@"C:\Users\demo\OneDrive\Family archive.zip", 50 * GiB, ExclusionCode.OnlineOnly);
        Expect(@"D:\Archive\Dashboard\.angular\cache", 30 * GiB, ExclusionCode.OtherVolume);
    }

    [Fact]
    public async Task Protected_and_empty_scenarios_offer_nothing()
    {
        foreach (var scenario in new[] { DemoScenario.AllProtected, DemoScenario.Empty })
        {
            var scan = await Service.RunDemoAsync(scenario);
            var plan = Service.CreatePlan(scan.Id, On("C", GoalKind.FreeAdditional, 20 * GiB));
            Assert.Empty(plan.Eligible);
            Assert.All(plan.Proposals, p => Assert.Equal(20 * GiB, p.ShortfallBytes));
        }
    }

    [Fact]
    public async Task Pins_survive_a_restart_and_shrink_the_plan()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        var bin = Service.GetFindings(scan.Id).Single(f => f.Path.EndsWith(@"ReportEngine\bin", StringComparison.Ordinal));
        Service.PinFinding(scan.Id, bin.Id);
        using var restarted = _fixture.Create();
        var plan = restarted.CreatePlan(scan.Id, On("C", GoalKind.FreeAdditional, 20 * GiB));
        Assert.Equal(8 * GiB, plan.For(PlanStrategy.LowestDisruption).ShortfallBytes);
        Assert.Contains(restarted.Explain(scan.Id, bin.Id, new Policy()).Exclusions, e => e.Code == ExclusionCode.Pinned);
        Assert.True(restarted.UnpinFinding(scan.Id, bin.Id));
        Assert.True(restarted.Explain(scan.Id, bin.Id, new Policy()).PassedProtections);
    }

    [Fact]
    public async Task Unpinning_the_model_still_leaves_it_protected()
    {
        var scan = await Service.RunDemoAsync(DemoScenario.Developer);
        var model = Service.GetFindings(scan.Id).Single(f => f.Category == FindingCategory.LocalModel);
        Assert.True(Service.UnpinFinding(scan.Id, model.Id));
        Assert.Equal([ExclusionCode.ProtectedCategory], Service.Explain(scan.Id, model.Id, new Policy()).Exclusions.Select(e => e.Code));
    }

    [Fact]
    public async Task Real_fixture_is_recognised_on_this_computer_and_then_removed()
    {
        var scan = await Service.RunRealFixtureAsync();
        Assert.True(scan.IsComplete);
        Assert.Equal(10, scan.Files);
        Assert.False(Directory.Exists(scan.Roots.Single()));
        var findings = Service.GetFindings(scan.Id);
        // Two .NET folders and one Angular cache pass. The active workspace does not.
        var passed = findings.Where(f => Eligibility.Evaluate(f, Make.Volume("x"), new Policy(), [], scan.StartedAt).Count == 0).ToList();
        Assert.Equal([FindingCategory.DotNetBuildOutput, FindingCategory.DotNetBuildOutput, FindingCategory.AngularCache], passed.Select(f => f.Category).Order());
        Assert.DoesNotContain(findings, f => f.Path.Contains("not-a-project", StringComparison.Ordinal));
    }
}

public sealed class StorageTests : IDisposable
{
    private readonly ServiceFixture _fixture = new();
    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Data_is_readable_only_by_its_owner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows access rules are checked in a separate test.");
#pragma warning disable CA1416
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_fixture.State));
        Assert.All(Directory.GetFiles(_fixture.State), f => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f)));
#pragma warning restore CA1416
    }

    [Fact]
    public void Data_is_readable_only_by_its_owner_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
#pragma warning disable CA1416
        var rules = new DirectoryInfo(_fixture.State).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
        var rule = Assert.Single(rules.Cast<System.Security.AccessControl.FileSystemAccessRule>().DistinctBy(r => r.IdentityReference));
        Assert.Equal(System.Security.Principal.WindowsIdentity.GetCurrent().User, rule.IdentityReference);
#pragma warning restore CA1416
    }

    [Fact]
    public void Shared_folder_with_other_files_is_refused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix permissions");
        using var folder = new TempFolder();
        folder.File("shared/someone-elses.txt");
#pragma warning disable CA1416
        File.SetUnixFileMode(folder.In("shared"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead);
#pragma warning restore CA1416
        Assert.Throws<StorageException>(() => new StateStore(folder.In("shared")));
    }

    [Fact]
    public async Task Cancelled_scan_leaves_nothing_behind()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _fixture.Service.RunDemoAsync(DemoScenario.Developer, null, stop.Token));
        Assert.Empty(_fixture.Service.ListScans());
        Assert.Equal(0L, Raw("SELECT (SELECT COUNT(*) FROM scans)+(SELECT COUNT(*) FROM findings)+(SELECT COUNT(*) FROM directories)"));
    }

    [Fact]
    public void Interrupted_scan_is_hidden_and_later_removed()
    {
        using (var store = new StateStore(_fixture.State))
        {
            // A crash skips both Complete and Dispose, so write the leftover row directly.
            Raw("INSERT INTO scans(id,started,status) VALUES('s-crash',1,'running'); INSERT INTO issues VALUES('s-crash',0,0,'x')");
            Assert.Empty(store.ListScans());
        }

        using (new StateStore(_fixture.State)) { }
        Assert.Equal(0L, Raw("SELECT COUNT(*) FROM issues"));
    }

    [Fact]
    public void Newer_database_is_refused_unchanged()
    {
        Raw("PRAGMA user_version=99");
        Assert.Throws<StorageException>(() => new StateStore(_fixture.State));
        Assert.Equal(99L, Raw("PRAGMA user_version"));
    }

    [Fact]
    public void Damaged_database_gives_advice_without_paths()
    {
        using var folder = new TempFolder();
        folder.File("s/state.db", [.. Enumerable.Repeat((byte)'x', 8192)]);
        var error = Assert.Throws<StorageException>(() => new StateStore(folder.In("s")));
        Assert.DoesNotContain(folder.Path, error.Message);
        Assert.Contains("damaged", error.Message);
    }

    [Fact]
    public async Task Clearing_history_removes_paths_but_keeps_pins()
    {
        await _fixture.Service.RunDemoAsync(DemoScenario.Developer);
        _fixture.Service.ClearHistory();
        Assert.Empty(_fixture.Service.ListScans());
        Assert.Single(_fixture.Service.GetPins());
        foreach (var file in Directory.GetFiles(_fixture.State))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            Assert.DoesNotContain("Holiday 2019", await reader.ReadToEndAsync());
        }
    }

    [Fact]
    public async Task Old_scans_are_dropped_by_retention()
    {
        _fixture.Service.Settings = new AppSettings { KeepScans = 2 };
        for (var i = 0; i < 4; i++) await _fixture.Service.RunDemoAsync(DemoScenario.Empty);
        Assert.Equal(2, _fixture.Service.ListScans().Count);
    }

    [Fact]
    public async Task Queries_filter_page_and_treat_wildcards_literally()
    {
        var scan = await _fixture.Service.RunDemoAsync(DemoScenario.Developer);
        var (first, total) = _fixture.Service.QueryFindings(scan.Id, new FindingQuery { Limit = 3 });
        var (second, _) = _fixture.Service.QueryFindings(scan.Id, new FindingQuery { Limit = 3, Offset = 3 });
        Assert.Equal(3, first.Count);
        Assert.Empty(first.Select(f => f.Id).Intersect(second.Select(f => f.Id)));
        Assert.True(first[0].LogicalBytes >= first[1].LogicalBytes);
        Assert.True(total > 6);
        Assert.Equal(0, _fixture.Service.QueryFindings(scan.Id, new FindingQuery { PathContains = "%" }).Total);
        Assert.Equal(1, _fixture.Service.QueryFindings(scan.Id, new FindingQuery { PathContains = "ଚିଠି" }).Total);
        Assert.All(_fixture.Service.QueryFindings(scan.Id, new FindingQuery { Tag = FindingTags.Old }).Items, f => Assert.True(f.LastActivity < DateTimeOffset.UtcNow.AddDays(-365)));
    }

    [Fact]
    public async Task Folder_rows_add_up()
    {
        var scan = await _fixture.Service.RunDemoAsync(DemoScenario.Developer);
        var roots = _fixture.Service.GetFolders(scan.Id, 0, "");
        Assert.Equal(scan.LogicalBytes, roots.Sum(r => r.LogicalBytes));
        var projects = roots.Single(r => r.Path == @"C:\Projects");
        Assert.Equal(projects.LogicalBytes, _fixture.Service.GetFolders(scan.Id, projects.Id, projects.Path).Sum(r => r.LogicalBytes));
    }

    [Fact]
    public async Task Scanning_a_folder_that_contains_our_data_skips_it()
    {
        var scan = await _fixture.Service.ScanAsync([Path.GetDirectoryName(_fixture.State)!]);
        Assert.Equal(1, scan.Issues[ScanIssueCode.OwnStateSkipped]);
        Assert.Equal(0, scan.Files);
    }

    private long Raw(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_fixture.State, StateStore.DatabaseName)};Pooling=False;Foreign Keys=False");
        connection.Open();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100
        command.CommandText = sql;
#pragma warning restore CA2100
        return command.ExecuteScalar() is long value ? value : -1;
    }
}

public sealed class CliTests : IDisposable
{
    private readonly ServiceFixture _fixture = new();
    public void Dispose() => _fixture.Dispose();

    private async Task<(int Code, string Out, string Error)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var code = await CommandLine.RunAsync(args, output, error, _fixture.Create);
        return (code, output.ToString(), error.ToString());
    }

    private async Task<JsonElement> Json(params string[] args)
    {
        var (code, output, error) = await Run([.. args, "--format", "json"]);
        Assert.Equal((0, ""), (code, error));
        var root = JsonDocument.Parse(output).RootElement;
        Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
        return root.GetProperty("data");
    }

    [Fact]
    public async Task Documented_commands_work_end_to_end()
    {
        var demo = await Json("demo", "--scenario", "developer", "--goal", "20GiB");
        var id = demo.GetProperty("scan").GetProperty("id").GetString()!;
        Assert.Equal(20 * ByteSize.GiB, demo.GetProperty("plan").GetProperty("proposals")[0].GetProperty("potentialBytes").GetInt64());

        var plan = (await Json("plan", "--scan", id, "--volume", "C", "--free-additional", "20GiB", "--offline")).GetProperty("plan");
        Assert.Equal(0, plan.GetProperty("actuallyFreedBytes").GetInt64());
        var finding = plan.GetProperty("excluded")[0].GetProperty("findingId").GetString()!;
        Assert.False((await Json("explain", "--scan", id, "--finding", finding)).GetProperty("passedProtections").GetBoolean());

        var second = (await Json("demo")).GetProperty("scan").GetProperty("id").GetString()!;
        Assert.True((await Json("compare", "--before", id, "--after", second)).GetProperty("isComparable").GetBoolean());
        Assert.Equal(4, (await Json("history")).GetArrayLength());
        foreach (string[] args in new[] { new[] { "demo" }, ["plan", "--scan", id, "--volume", "c:", "--reach-free", "20GiB"], ["explain", "--scan", id, "--finding", finding], ["compare", "--before", id, "--after", second], ["history"], ["pin", "list"], ["history", "clear"] })
            Assert.Equal(0, (await Run(args)).Code);
    }

    [Fact]
    public async Task Real_scan_needs_a_root_and_reports_what_it_found()
    {
        using var folder = new TempFolder();
        folder.File("app/app.csproj", 10, DateTimeOffset.UtcNow.AddDays(-90));
        folder.File("app/bin/Release/app.dll", 9000, DateTimeOffset.UtcNow.AddDays(-90));
        Assert.Equal(ExitCodes.Usage, (await Run("scan")).Code);
        var data = await Json("scan", "--root", folder.Path);
        Assert.Equal(folder.In("app/bin"), data.GetProperty("findings")[0].GetProperty("path").GetString());
        Assert.Equal(0, (await Run("scan", "--root", folder.Path, "--duplicates")).Code);
    }

    [Theory]
    [InlineData(ExitCodes.Usage, "plan", "--scan", "x")]
    [InlineData(ExitCodes.Usage, "plan", "--scan", "x", "--free-additional", "1GiB", "--reach-free", "1GiB")]
    [InlineData(ExitCodes.Usage, "plan", "--scan", "x", "--free-additional", "lots")]
    [InlineData(ExitCodes.Usage, "plan", "--scan", "x", "--free-additional", "0")]
    [InlineData(ExitCodes.Usage, "demo", "--scenario", "nope")]
    [InlineData(ExitCodes.Usage, "delete", "everything")]
    [InlineData(ExitCodes.Usage, "report", "--scan", "x", "--redact", "false")]
    [InlineData(ExitCodes.NotFound, "plan", "--scan", "x", "--free-additional", "1GiB")]
    [InlineData(ExitCodes.UnsafeRoot, "scan", "--root", "this-folder-does-not-exist")]
    public async Task Exit_codes_and_streams_are_stable(int expected, params string[] args)
    {
        var (code, output, error) = await Run(args);
        Assert.Equal(expected, code);
        Assert.Empty(output);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task Shared_report_leaks_no_names_paths_or_identifiers()
    {
        using var folder = new TempFolder();
        folder.File("Asha Private/secret-project.csproj", 10, Make.Idle);
        folder.File("Asha Private/bin/Release/secret.dll", 9000, Make.Idle);
        var scan = await _fixture.Service.ScanAsync([folder.Path]);
        var (code, output, _) = await Run("report", "--scan", scan.Id, "--redact");
        Assert.Equal(0, code);
        var findings = _fixture.Service.GetFindings(scan.Id);
        var secrets = new List<string> { "Asha", "secret", Path.GetFileName(folder.Path), scan.Id, scan.Volumes[0].Key, Environment.MachineName };
        secrets.AddRange(findings.Select(f => f.Id));
        // "root" is also part of the field name rootCount.
        if (Environment.UserName is { Length: > 3 } and not "root") secrets.Add(Environment.UserName);
        Assert.NotEmpty(findings);
        foreach (var secret in secrets) Assert.DoesNotContain(secret, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("path", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Terminal_control_codes_in_names_are_shown_not_run() =>
        Assert.Equal("a\\u001b[2Jb\\u202ec ଓ", Renderer.Safe("a\u001b[2Jb\u202ec ଓ"));

    [Fact]
    public async Task Unexpected_errors_do_not_print_details()
    {
        var error = new StringWriter();
        var code = await CommandLine.RunAsync(["history"], TextWriter.Null, error, () => throw new IOException("C:\\Users\\asha\\x"));
        Assert.Equal(ExitCodes.Failure, code);
        Assert.DoesNotContain("asha", error.ToString());
    }
}

public class ComparisonTests
{
    [Fact]
    public void Reports_changes_and_flags_what_cannot_be_compared()
    {
        var before = Make.Session(Make.Volume(free: 10)) with { Id = "a", LogicalBytes = 100 };
        var after = Make.Session(Make.Volume(free: 25)) with { Id = "b", LogicalBytes = 60, StartedAt = Make.Now.AddDays(1) };
        var result = Comparer.Compare(before, [Make.Finding("x", 40)], after, []);
        Assert.True(result.IsComparable);
        Assert.Equal(-40, Assert.Single(result.Categories).DeltaBytes);
        Assert.Equal(15, Assert.Single(result.Volumes).DeltaBytes);

        var different = after with { Roots = ["/other"], RuleSetVersion = "2.0.0", Issues = new Dictionary<ScanIssueCode, long> { [ScanIssueCode.AccessDenied] = 1 } };
        Assert.Equal(3, Comparer.Compare(before, [], different, []).Warnings.Count);
    }
}

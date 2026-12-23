using System.CommandLine;
using ArxCleaner.Application;
using ArxCleaner.Application.Demo;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;

namespace ArxCleaner.Cli;

/// <summary>Documented in docs/cli.md. Changing a value is a breaking change.</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
    public const int NotFound = 3;
    public const int UnsafeRoot = 4;
    public const int Storage = 5;
    public const int Cancelled = 130;
}

public enum OutputFormat { Text, Json }

public static class CommandLine
{
    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, Func<ArxService>? createService = null)
    {
        var root = Build(output, error, createService ?? ArxService.CreateDefault);
        var parsed = root.Parse(args);
        if (parsed.Errors.Count > 0)
        {
            foreach (var problem in parsed.Errors) await error.WriteLineAsync(problem.Message).ConfigureAwait(false);
            await error.WriteLineAsync("Run “arxcleaner --help” for usage.").ConfigureAwait(false);
            return ExitCodes.Usage;
        }

        try
        {
            return await parsed.InvokeAsync(new InvocationConfiguration { Output = output, Error = error, EnableDefaultExceptionHandler = false }).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            var (code, message) = e switch
            {
                OperationCanceledException => (ExitCodes.Cancelled, "Cancelled. Nothing was saved."),
                NotFoundException => (ExitCodes.NotFound, e.Message),
                UnsafeRootException => (ExitCodes.UnsafeRoot, e.Message),
                StorageException => (ExitCodes.Storage, e.Message),
                PlatformNotSupportedException or InvalidOperationException { Source: "ArxCleaner.Core" } => (ExitCodes.Failure, e.Message),
                // Other messages can contain file names, so only the type is shown.
                _ => (ExitCodes.Failure, $"Something went wrong ({e.GetType().Name}). Set ARXCLEANER_DEBUG=1 to see details, which may include file names."),
            };
            await error.WriteLineAsync(message).ConfigureAwait(false);
            if (Environment.GetEnvironmentVariable("ARXCLEANER_DEBUG") == "1") await error.WriteLineAsync(e.ToString()).ConfigureAwait(false);
            return code;
        }
    }

    private static RootCommand Build(TextWriter output, TextWriter error, Func<ArxService> createService)
    {
        var format = new Option<OutputFormat>("--format") { Description = "text for people, json for scripts", Recursive = true, DefaultValueFactory = _ => OutputFormat.Text };
        var root = new RootCommand("Plan a disk cleanup around a goal. " + Narrator.SimulationNotice) { format };

        int With(ParseResult result, Func<ArxService, Renderer, int> action)
        {
            using var service = createService();
            return action(service, new Renderer(output, result.GetValue(format)));
        }

        root.Subcommands.Add(Demo(format, output, error, createService));
        root.Subcommands.Add(Scan(format, output, error, createService));
        root.Subcommands.Add(PlanCommand(With));

        var scan = ScanOption();
        var finding = new Option<string>("--finding") { Description = "Finding ID shown by scan or plan", Required = true };
        var offline = OfflineOption();
        var explain = new Command("explain", "Explain what an item is and why it is or is not eligible") { scan, finding, offline };
        explain.SetAction(r => With(r, (service, render) =>
        {
            render.Explanation(service.Explain(r.GetRequiredValue(scan), r.GetRequiredValue(finding), service.DefaultPolicy(r.GetValue(offline))));
            return ExitCodes.Success;
        }));
        root.Subcommands.Add(explain);

        var before = new Option<string>("--before") { Description = "ID of the earlier scan", Required = true };
        var after = new Option<string>("--after") { Description = "ID of the later scan", Required = true };
        var compare = new Command("compare", "Compare two scans of the same folders") { before, after };
        compare.SetAction(r => With(r, (service, render) =>
        {
            render.Comparison(service.Compare(r.GetRequiredValue(before), r.GetRequiredValue(after)));
            return ExitCodes.Success;
        }));
        root.Subcommands.Add(compare);

        var reportScan = ScanOption();
        var redact = new Option<bool>("--redact") { Description = "Leave out names and paths. Always on; accepted so scripts can be explicit", DefaultValueFactory = _ => true };
        var report = new Command("report", "Write a shareable JSON summary without names, paths or identifiers") { reportScan, redact };
        report.Validators.Add(r => { if (!r.GetValue(redact)) r.AddError("Reports are always redacted. Use scan or explain to see names on this computer."); });
        report.SetAction(r => With(r, (service, _) =>
        {
            new Renderer(output, OutputFormat.Json).Report(service.CreateReport(r.GetRequiredValue(reportScan)));
            return ExitCodes.Success;
        }));
        root.Subcommands.Add(report);

        root.Subcommands.Add(Pins(With));
        root.Subcommands.Add(History(With));
        return root;
    }

    private static Command Demo(Option<OutputFormat> format, TextWriter output, TextWriter error, Func<ArxService> createService)
    {
        var scenario = new Option<string>("--scenario") { Description = "developer, all-protected or empty", DefaultValueFactory = _ => "developer" };
        scenario.AcceptOnlyFromAmong("developer", "all-protected", "empty");
        var goal = SizeOption("--goal", "Space to free on top of what is free now, such as 20GiB");
        var reach = SizeOption("--reach-free", "Total free space to end with, such as 20GiB");
        var strategy = StrategyOption();
        var command = new Command("demo", "Show a plan for a made-up computer. Your own files are not looked at") { scenario, goal, reach, strategy };
        OnlyOneGoal(command, goal, reach, required: false);
        command.SetAction(async (r, cancellation) =>
        {
            using var service = createService();
            var render = new Renderer(output, r.GetValue(format));
            var kind = r.GetValue(scenario) switch { "all-protected" => DemoScenario.AllProtected, "empty" => DemoScenario.Empty, _ => DemoScenario.Developer };
            ScanSession? real = null;
            if (NativeFileSystem.IsSupported) real = await service.RunRealFixtureAsync(cancellation).ConfigureAwait(false);
            else await error.WriteLineAsync("The part of the demo that uses real files is not available on this computer.").ConfigureAwait(false);
            var scan = await service.RunDemoAsync(kind, null, cancellation).ConfigureAwait(false);
            var target = r.GetValue(reach) is { } final ? new Goal(GoalKind.ReachFree, final) : new Goal(GoalKind.FreeAdditional, r.GetValue(goal) ?? 20 * ByteSize.GiB);
            var plan = service.CreatePlan(scan.Id, new PlanRequest { VolumeId = "C", Goal = target, Policy = service.DefaultPolicy() });
            render.Demo(real, scan, plan, ParseStrategy(r.GetValue(strategy)));
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command Scan(Option<OutputFormat> format, TextWriter output, TextWriter error, Func<ArxService> createService)
    {
        var roots = new Option<string[]>("--root") { Description = "Folder to scan. Repeat for more than one", Required = true, Arity = ArgumentArity.OneOrMore };
        var duplicates = new Option<bool>("--duplicates") { Description = "Also find exact duplicates. This reads file contents in the chosen folders" };
        var minimum = SizeOption("--duplicates-min-size", "Ignore smaller files when looking for duplicates (default 1MiB)");
        var command = new Command("scan", "Look through folders you choose. Reads names, sizes and dates only") { roots, duplicates, minimum };
        command.SetAction(async (r, cancellation) =>
        {
            using var service = createService();
            var progress = Console.IsErrorRedirected || error != Console.Error ? null : new ConsoleProgress(error);
            ScanSession scan;
            try
            {
                scan = await service.ScanAsync(r.GetRequiredValue(roots),
                    r.GetValue(duplicates) ? new DuplicateOptions(r.GetValue(minimum) ?? ByteSize.MiB) : null, progress, cancellation).ConfigureAwait(false);
            }
            finally { progress?.Clear(); }

            if (!scan.IsComplete)
                await error.WriteLineAsync("Some items could not be examined, so the results are incomplete. Affected folders are never proposed.").ConfigureAwait(false);
            new Renderer(output, r.GetValue(format)).Scan(scan, service.GetFindings(scan.Id), service.GetIssues(scan.Id));
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command PlanCommand(Func<ParseResult, Func<ArxService, Renderer, int>, int> with)
    {
        var scan = ScanOption();
        var volume = new Option<string?>("--volume") { Description = "Drive to free space on, such as C. Not needed when the scan covers one drive" };
        var additional = SizeOption("--free-additional", "Space to free on top of what is free now");
        var reach = SizeOption("--reach-free", "Total free space to end with");
        var offline = OfflineOption();
        var strategy = StrategyOption();
        var command = new Command("plan", "Propose the smallest practical set of items for a goal, without changing anything") { scan, volume, additional, reach, offline, strategy };
        OnlyOneGoal(command, additional, reach, required: true);
        command.SetAction(r => with(r, (service, render) =>
        {
            var session = service.GetScan(r.GetRequiredValue(scan));
            var goal = r.GetValue(reach) is { } final ? new Goal(GoalKind.ReachFree, final) : new Goal(GoalKind.FreeAdditional, r.GetValue(additional)!.Value);
            render.Plan(service.CreatePlan(session.Id, new PlanRequest
            {
                VolumeId = ArxService.ResolveVolume(session, r.GetValue(volume)).Id,
                Goal = goal,
                Policy = service.DefaultPolicy(r.GetValue(offline)),
            }), ParseStrategy(r.GetValue(strategy)));
            return ExitCodes.Success;
        }));
        return command;
    }

    private static Command Pins(Func<ParseResult, Func<ArxService, Renderer, int>, int> with)
    {
        var command = new Command("pin", "Keep items out of every plan");
        var scan = ScanOption();
        var finding = new Option<string>("--finding") { Description = "Finding ID", Required = true };
        var add = new Command("add", "Protect an item and everything inside it") { scan, finding };
        add.SetAction(r => with(r, (service, render) =>
        {
            service.PinFinding(r.GetRequiredValue(scan), r.GetRequiredValue(finding));
            render.Message("Pinned. It will be left out of every plan until you remove the pin.");
            return ExitCodes.Success;
        }));
        var remove = new Command("remove", "Remove a pin. Other protections still apply") { scan, finding };
        remove.SetAction(r => with(r, (service, render) =>
        {
            if (!service.UnpinFinding(r.GetRequiredValue(scan), r.GetRequiredValue(finding))) throw new NotFoundException("That item has no pin of its own. A pin on a folder around it may be protecting it.");
            render.Message("Pin removed. Other protections still apply.");
            return ExitCodes.Success;
        }));
        var list = new Command("list", "List pins");
        list.SetAction(r => with(r, (service, render) => { render.Pins(service.GetPins()); return ExitCodes.Success; }));
        command.Add(add);
        command.Add(remove);
        command.Add(list);
        return command;
    }

    private static Command History(Func<ParseResult, Func<ArxService, Renderer, int>, int> with)
    {
        var command = new Command("history", "List saved scans");
        command.SetAction(r => with(r, (service, render) => { render.History(service.ListScans()); return ExitCodes.Success; }));
        var clear = new Command("clear", "Forget every saved scan. Pins and settings are kept, and your files are not touched");
        clear.SetAction(r => with(r, (service, render) =>
        {
            service.ClearHistory();
            render.Message("Scan history cleared. Pins and settings were kept.");
            return ExitCodes.Success;
        }));
        command.Add(clear);
        return command;
    }

    private static Option<string> ScanOption() => new("--scan") { Description = "Scan ID shown by scan, demo or history", Required = true };

    private static Option<bool> OfflineOption() => new("--offline") { Description = "Leave out anything that may need the internet to come back" };

    private static Option<string> StrategyOption()
    {
        var option = new Option<string>("--strategy") { Description = "lowest-disruption, least-redownload or fewest-actions", DefaultValueFactory = _ => "lowest-disruption" };
        option.AcceptOnlyFromAmong("lowest-disruption", "least-redownload", "fewest-actions");
        return option;
    }

    private static PlanStrategy ParseStrategy(string? value) => value switch
    {
        "least-redownload" => PlanStrategy.LeastRedownload,
        "fewest-actions" => PlanStrategy.FewestActions,
        _ => PlanStrategy.LowestDisruption,
    };

    private static Option<long?> SizeOption(string name, string description) => new(name)
    {
        Description = description,
        CustomParser = result =>
        {
            if (ByteSize.TryParse(result.Tokens[0].Value, out var bytes) && bytes > 0) return bytes;
            result.AddError($"{name} needs a size above zero, such as 20GiB.");
            return null;
        },
    };

    private static void OnlyOneGoal(Command command, Option<long?> additional, Option<long?> reach, bool required) => command.Validators.Add(result =>
    {
        var count = (result.GetResult(additional) is null ? 0 : 1) + (result.GetResult(reach) is null ? 0 : 1);
        if (count > 1) result.AddError($"Use either {additional.Name} or {reach.Name}, not both.");
        if (count == 0 && required) result.AddError($"Set a goal with {additional.Name} or {reach.Name}.");
    });

    private sealed class ConsoleProgress(TextWriter error) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => error.Write($"\r{value.Stage}: {value.Files} files, {value.Directories} folders, {ByteSize.Format(value.LogicalBytes)}   ");
        public void Clear() => error.Write("\r" + new string(' ', 78) + "\r");
    }
}

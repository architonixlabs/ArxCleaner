using System.Text.Json;
using ArxCleaner.Application;
using ArxCleaner.Cli;
using ArxCleaner.Core;
using ArxCleaner.Desktop.ViewModels;
using ArxCleaner.Desktop.Views;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ArxCleaner.Desktop.Tests;

public sealed class MainWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("arxcleaner-ui-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly ArxService _service;
    private readonly MainViewModel _model;

    public MainWindowTests()
    {
        _service = Create();
        _model = new MainViewModel(_service, _dialogs);
    }

    private ArxService Create() => new(new StateStore(Path.Combine(_folder, "state")), RuleSet.LoadBundled(), TimeProvider.System, NativeFileSystem.Create);

    public void Dispose()
    {
        _service.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class FakeDialogs : IDialogs
    {
        public string? Folder { get; set; }
        public string? Saved { get; private set; }
        public Task<string?> PickFolderAsync() => Task.FromResult(Folder);
        public Task<bool> SaveTextAsync(string suggestedName, string content)
        {
            Saved = content;
            return Task.FromResult(true);
        }
    }

    private MainWindow Show()
    {
        var window = new MainWindow { DataContext = _model };
        window.Show();
        return window;
    }

    /// <summary>Waits for background work started by property changes.</summary>
    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(condition(), "Timed out waiting for the window to update.");
    }

    [AvaloniaFact]
    public async Task Demo_shows_the_same_plan_as_the_command_line()
    {
        await _model.RunDemoCommand.ExecuteAsync(null);
        foreach (var (reach, goal, args) in new[] { (false, "20", new[] { "--free-additional", "20GiB" }), (false, "25", ["--free-additional", "25GiB"]), (true, "20", ["--reach-free", "20GiB"]) })
        {
            _model.IsReachFree = reach;
            _model.GoalText = goal;
            await Until(() => _model.Plan!.Goal == new Goal(reach ? GoalKind.ReachFree : GoalKind.FreeAdditional, long.Parse(goal, System.Globalization.CultureInfo.InvariantCulture) * ByteSize.GiB));

            var output = new StringWriter();
            Assert.Equal(0, await CommandLine.RunAsync(["plan", "--scan", _model.Scan!.Id, "--volume", "C", .. args, "--format", "json"], output, TextWriter.Null, Create));
            var fromCli = JsonDocument.Parse(output.ToString()).RootElement.GetProperty("data").GetProperty("plan");
            var proposal = fromCli.GetProperty("proposals")[0];
            Assert.Equal(proposal.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()), _model.Proposed.Select(p => p.Id));
            Assert.Equal(proposal.GetProperty("potentialBytes").GetInt64(), _model.Proposal!.PotentialBytes);
            Assert.Equal(proposal.GetProperty("shortfallBytes").GetInt64(), _model.Proposal.ShortfallBytes);
            Assert.Equal(fromCli.GetProperty("excluded").EnumerateArray().Select(i => i.GetProperty("findingId").GetString()), _model.Excluded.Select(e => e.Id));
        }

        Assert.Contains(_model.Figures, f => f is { Label: "Actually freed so far", Value: "0 B" });
    }

    [AvaloniaFact]
    public async Task Pinning_from_the_drawer_changes_the_plan()
    {
        await _model.RunDemoCommand.ExecuteAsync(null);
        await _model.ExplainCommand.ExecuteAsync(_model.Proposed[1].Id);
        Assert.Equal("Eligible in a simulation", _model.DrawerHeading);
        await _model.TogglePinCommand.ExecuteAsync(null);
        Assert.True(_model.IsPinnedHere);
        Assert.Equal("Why it is left out", _model.DrawerHeading);
        Assert.Equal(8 * ByteSize.GiB, _model.Proposal!.ShortfallBytes);
        await _model.TogglePinCommand.ExecuteAsync(null);
        Assert.Equal(0, _model.Proposal!.ShortfallBytes);
    }

    [AvaloniaFact]
    public async Task Invalid_goal_is_explained_and_keeps_the_last_plan()
    {
        await _model.RunDemoCommand.ExecuteAsync(null);
        var plan = _model.Plan;
        _model.GoalText = "lots";
        await Until(() => _model.GoalError.Length > 0);
        Assert.Same(plan, _model.Plan);
        _model.GoalText = "500MiB";
        await Until(() => _model.Plan!.RequiredBytes == 500 * ByteSize.MiB);
        Assert.Empty(_model.GoalError);
    }

    [AvaloniaFact]
    public async Task Choosing_a_folder_scans_only_that_folder()
    {
        await _model.ChooseFolderCommand.ExecuteAsync(null); // dismissed picker
        Assert.True(_model.NoScan);
        _dialogs.Folder = Directory.CreateDirectory(Path.Combine(_folder, "chosen", "empty")).Parent!.FullName;
        await _model.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Single(_model.Scan!.Roots);
        Assert.Equal(2, _model.Scan.Directories);

        _dialogs.Folder = Path.Combine(_folder, "missing");
        await _model.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Equal("That folder does not exist.", _model.Message);
        Assert.NotNull(_model.Scan); // the earlier result is still there
    }

    [AvaloniaFact]
    public async Task Folders_items_and_history_can_be_browsed()
    {
        await _model.RunDemoCommand.ExecuteAsync(null);
        var projects = _model.Folders.Single(f => f.Row.Path == @"C:\Projects");
        await _model.OpenFolderCommand.ExecuteAsync(projects);
        Assert.Equal(@"C:\Projects", _model.FolderPath);
        Assert.True(_model.FolderUpCommand.CanExecute(null));
        await _model.FolderUpCommand.ExecuteAsync(null);
        Assert.False(_model.CanGoUp);

        _model.Filter = _model.Filters.Single(f => f.Name == "Empty folders");
        await Until(() => _model.Items.Count == 1);
        _model.Filter = _model.Filters[0];
        _model.Search = "zzz";
        await Until(() => _model.ItemsSummary == "Nothing matches.");

        await _model.RunDemoCommand.ExecuteAsync(null);
        (_model.CompareAfter, _model.CompareBefore) = (_model.History[0], _model.History[1]);
        await _model.CompareCommand.ExecuteAsync(null);
        Assert.All(_model.ComparisonRows, r => Assert.Equal("0 B", r.Value));

        await _model.ExportReportCommand.ExecuteAsync(null);
        Assert.DoesNotContain("Projects", _dialogs.Saved);
        await _model.ClearHistoryCommand.ExecuteAsync(null);
        Assert.True(_model.NoScan);
        Assert.Empty(_model.History);
    }

    [AvaloniaFact]
    public void Settings_survive_a_restart()
    {
        _model.ThemeIndex = 2;
        _model.RecentDays = 45;
        var again = new MainViewModel(_service, _dialogs);
        Assert.Equal((2, 45), (again.ThemeIndex, again.RecentDays));
        Assert.Equal(("dark", 45), (_service.Settings.Theme, _service.Settings.RecentDays));
        _model.ThemeIndex = 0;
    }

    [AvaloniaFact]
    public async Task Keyboard_opens_details_and_escape_returns_focus()
    {
        var window = Show();
        await _model.RunDemoCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var grid = window.FindControl<DataGrid>("ExcludedGrid")!;
        grid.Focus();
        grid.SelectedIndex = 0;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Until(() => _model.IsDrawerOpen);
        await Until(() => window.FindControl<Button>("CloseDrawerButton")!.IsFocused);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Until(() => !_model.IsDrawerOpen);
        Assert.True(grid.IsKeyboardFocusWithin);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Every_control_has_an_accessible_name()
    {
        var window = Show();
        await _model.RunDemoCommand.ExecuteAsync(null);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        for (var tab = 0; tab < tabs.ItemCount; tab++)
        {
            _model.Tab = tab;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var controls = window.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.TemplatedParent is null && (c is Button or TextBox or ComboBox or DataGrid or ListBox or NumericUpDown or GoalRuler));
            foreach (var control in controls)
            {
                var name = ControlAutomationPeer.CreatePeerForElement(control).GetName();
                Assert.False(string.IsNullOrWhiteSpace(name), $"{control.GetType().Name} “{control.Name}” on tab {tab} has no accessible name.");
            }
        }

        window.Close();
    }

    /// <summary>Writes the pictures reviewed by people. Set ARXCLEANER_SCREENSHOTS to a folder to keep them.</summary>
    [AvaloniaFact]
    public async Task Every_view_renders_in_both_themes()
    {
        var target = Environment.GetEnvironmentVariable("ARXCLEANER_SCREENSHOTS");
        var window = Show();
        void Capture(string name)
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (target is not null) frame.Save(Path.Combine(Directory.CreateDirectory(target).FullName, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }

        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Avalonia.Application.Current!.RequestedThemeVariant = theme;
            _model.GoalText = "20";
            if (_model.NoScan) Capture($"{theme}-start");
            await _model.RunDemoCommand.ExecuteAsync(null);
            string[] names = ["plan", "folders", "items", "issues", "history", "settings"];
            for (var tab = 0; tab < names.Length; tab++)
            {
                _model.Tab = tab;
                Capture($"{theme}-{names[tab]}");
            }

            _model.Tab = 0;
            _model.GoalText = "25";
            await Until(() => _model.Proposal!.ShortfallBytes > 0);
            await _model.ExplainCommand.ExecuteAsync(_model.Excluded.Single(e => e.Path.EndsWith("node_modules", StringComparison.Ordinal)).Id);
            Capture($"{theme}-short-with-drawer");
            _model.CloseDrawerCommand.Execute(null);
        }

        Avalonia.Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        window.Close();
    }
}

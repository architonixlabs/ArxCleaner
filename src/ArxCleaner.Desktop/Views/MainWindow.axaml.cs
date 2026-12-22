using ArxCleaner.Desktop.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ArxCleaner.Desktop.Views;

public partial class MainWindow : Window
{
    private Control? _returnFocusTo;

    public MainWindow()
    {
        InitializeComponent();
        // Enter opens the current row in every list, matching a double click.
        FolderGrid.AddHandler(KeyDownEvent, OnFolderKey, RoutingStrategies.Tunnel);
        ItemGrid.AddHandler(KeyDownEvent, OnItemKey, RoutingStrategies.Tunnel);
        ExcludedGrid.AddHandler(KeyDownEvent, OnItemKey, RoutingStrategies.Tunnel);
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model) return;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(MainViewModel.IsDrawerOpen)) return;
            // Keyboard and screen reader users land in the details, and return to where they were.
            if (model.IsDrawerOpen)
            {
                if (!Drawer.IsKeyboardFocusWithin) _returnFocusTo = FocusManager?.GetFocusedElement() as Control;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => CloseDrawerButton.Focus());
            }
            else
            {
                _returnFocusTo?.Focus();
                _returnFocusTo = null;
            }
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Model is { } model)
        {
            if (model.IsDrawerOpen) { model.CloseDrawerCommand.Execute(null); e.Handled = true; }
            else if (model.IsBusy) { model.CancelScanCommand.Execute(null); e.Handled = true; }
        }

        base.OnKeyDown(e);
    }

    private void OnFolderKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model) return;
        if (e.Key == Key.Enter) { model.OpenFolderCommand.Execute(FolderGrid.SelectedItem as FolderRow); e.Handled = true; }
        else if (e.Key == Key.Back && model.CanGoUp) { model.FolderUpCommand.Execute(null); e.Handled = true; }
    }

    private void OnFolderDoubleTapped(object? sender, TappedEventArgs e) => Model?.OpenFolderCommand.Execute(FolderGrid.SelectedItem as FolderRow);

    private void OnItemKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Explain(sender);
        e.Handled = true;
    }

    private void OnItemDoubleTapped(object? sender, TappedEventArgs e) => Explain(sender);

    private void Explain(object? sender) => Model?.ExplainCommand.Execute((sender as DataGrid)?.SelectedItem switch
    {
        FindingRow row => row.Id,
        ExcludedRow row => row.Id,
        _ => null,
    });

    private void OnAskClear(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model) model.ConfirmClear = true;
    }

    private void OnKeepHistory(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model) model.ConfirmClear = false;
    }
}

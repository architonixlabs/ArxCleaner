using ArxCleaner.Application;
using ArxCleaner.Desktop.ViewModels;
using ArxCleaner.Desktop.Views;
using ArxCleaner.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace ArxCleaner.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var service = ArxService.CreateDefault();
                desktop.Exit += (_, _) => service.Dispose();
                var window = new MainWindow();
                window.DataContext = new MainViewModel(service, new WindowDialogs(window));
                desktop.MainWindow = window;
            }
            catch (StorageException e)
            {
                // Without its data folder the app cannot keep pins, so it explains and stops here.
                desktop.MainWindow = new Window
                {
                    Title = "ArxCleaner",
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    Content = new TextBlock { Text = "ArxCleaner could not start.\n\n" + e.Message, Margin = new Thickness(24), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(string theme)
    {
        if (Current is { } app)
            app.RequestedThemeVariant = theme switch { "light" => ThemeVariant.Light, "dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
    }
}

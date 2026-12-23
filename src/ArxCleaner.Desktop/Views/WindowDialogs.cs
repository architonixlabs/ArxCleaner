using ArxCleaner.Desktop.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace ArxCleaner.Desktop.Views;

internal sealed class WindowDialogs(Window window) : IDialogs
{
    public async Task<string?> PickFolderAsync()
    {
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose a folder to scan", AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public async Task<bool> SaveTextAsync(string suggestedName, string content)
    {
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save report", SuggestedFileName = suggestedName, DefaultExtension = "json" });
        if (file is null) return false;
        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(content);
        return true;
    }
}

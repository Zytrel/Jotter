using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Jotter.Core;

namespace Jotter.App;

/// <summary>The dialogs of the desktop for choosing a folder or files.</summary>
static class Pick
{
    public static async Task<string?> FolderAsync(Window window, string? startIn)
    {
        var start = startIn is { Length: > 0 } && Directory.Exists(startIn) ? await window.StorageProvider.TryGetFolderFromPathAsync(startIn) : null;
        var chosen = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { SuggestedStartLocation = start });
        return chosen.Count > 0 ? chosen[0].TryGetLocalPath() : null;
    }

    public static async Task<IReadOnlyList<string>> AudioAsync(Window window)
    {
        // File names are told apart by case here.
        var kinds = new FilePickerFileType(Strings.Get("AudioFiles")) { Patterns = NoteProcessor.Extensions.SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToList() };
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, FileTypeFilter = [kinds] });
        return chosen.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public static async Task<string?> JsonAsync(Window window, string title)
    {
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
        return chosen.Count > 0 ? chosen[0].TryGetLocalPath() : null;
    }
}

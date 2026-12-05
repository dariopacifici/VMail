using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VMail.ViewModels;

namespace VMail.Views;

/// <summary>Native file pickers (Windows, macOS, KDE/GTK portals on Linux) through Avalonia.</summary>
public sealed class FileDialogs(TopLevel topLevel) : IFileDialogs
{
    private string? _lastFolder;

    private IStorageProvider Storage => topLevel.StorageProvider;

    public async Task<IReadOnlyList<string>> PickFilesAsync()
    {
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Allega file",
            AllowMultiple = true,
            SuggestedStartLocation = await StartFolderAsync()
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        Remember(paths.FirstOrDefault());
        return paths;
    }

    public async Task<SaveTarget?> SaveFileAsync(string suggestedName)
    {
        var extension = Path.GetExtension(suggestedName).TrimStart('.');
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Salva allegato",
            SuggestedFileName = suggestedName,
            DefaultExtension = extension.Length > 0 ? extension : null,
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolderAsync()
        });
        if (file is null)
        {
            return null;
        }

        var path = file.TryGetLocalPath();
        Remember(path);
        return new SaveTarget(await file.OpenWriteAsync(), path);
    }

    public async Task<string?> PickFolderAsync()
    {
        var folders = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Salva tutti gli allegati in…",
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolderAsync()
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path is not null)
        {
            _lastFolder = path;
        }

        return path;
    }

    private void Remember(string? filePath)
    {
        if (filePath is not null)
        {
            _lastFolder = Path.GetDirectoryName(filePath);
        }
    }

    private async Task<IStorageFolder?> StartFolderAsync()
    {
        if (_lastFolder is not null && await Storage.TryGetFolderFromPathAsync(_lastFolder) is { } last)
        {
            return last;
        }

        return await Storage.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads);
    }
}

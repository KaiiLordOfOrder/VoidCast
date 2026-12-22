using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using StreamerHub.ViewModels;

namespace StreamerHub;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();
    }

    private async void BrowseThumbnail_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Stream Thumbnail",
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("Image Files")
                {
                    Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" }
                }
            }
        });

        if (files.Count > 0)
        {
            vm.ThumbnailPath = files[0].Path.LocalPath;
            vm.StatusMessage = $"Selected thumbnail: {files[0].Name}";
        }
    }
}

using System.Windows;
using PrintPal.Presentation.ViewModels;

namespace PrintPal.App;

/// <summary>Only translates drag-and-drop events into a view-model call; everything else is bound.</summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && DataContext is MainViewModel main)
            await main.HandleDropAsync(paths);
    }
}

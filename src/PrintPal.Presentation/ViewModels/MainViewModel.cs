using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Presentation.Services;

namespace PrintPal.Presentation.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public const int LabelTab = 0, QueueTab = 1, HistoryTab = 2, StickersTab = 3, SettingsTab = 4;

    public MainViewModel(AppEnvironment env)
    {
        Label = new LabelViewModel(env);
        Queue = new QueueViewModel(env);
        History = new HistoryViewModel(env);
        Stickers = new StickersViewModel(env);
        Settings = new SettingsViewModel(env);

        Label.Printed += (_, _) => History.Refresh();
        Queue.Printed += (_, _) => History.Refresh();
        Settings.Saved += (_, _) => Label.ReloadPrinters();
    }

    public LabelViewModel Label { get; }
    public QueueViewModel Queue { get; }
    public HistoryViewModel History { get; }
    public StickersViewModel Stickers { get; }
    public SettingsViewModel Settings { get; }

    [ObservableProperty] private int selectedTabIndex;

    /// <summary>Ctrl+O</summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        SelectedTabIndex = LabelTab;
        await Label.OpenFilesCommand.ExecuteAsync(null);
    }

    /// <summary>Ctrl+V</summary>
    [RelayCommand]
    private async Task PasteAsync()
    {
        SelectedTabIndex = LabelTab;
        await Label.PasteCommand.ExecuteAsync(null);
    }

    /// <summary>Ctrl+P</summary>
    [RelayCommand]
    private async Task PrintAsync()
    {
        switch (SelectedTabIndex)
        {
            case QueueTab: await Queue.PrintAllCommand.ExecuteAsync(null); break;
            case StickersTab: await Stickers.PrintCommand.ExecuteAsync(null); break;
            default: await Label.PrintCommand.ExecuteAsync(null); break;
        }
    }

    /// <summary>Ctrl+R: print the most recent label again.</summary>
    [RelayCommand]
    private Task ReprintLastAsync() => History.ReprintLastAsync();

    /// <summary>Files dropped on the window: one opens in the Label tab, several go to the queue.</summary>
    public async Task HandleDropAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        if (paths.Count == 1)
        {
            SelectedTabIndex = LabelTab;
            await Label.OpenAsync(paths[0]);
        }
        else
        {
            SelectedTabIndex = QueueTab;
            await Queue.AddAsync(paths);
        }
    }
}

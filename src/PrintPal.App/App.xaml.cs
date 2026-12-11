using System.IO;
using System.Windows;
using PrintPal.App.Services;
using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Pipeline;
using PrintPal.Presentation.Services;
using PrintPal.Presentation.ViewModels;

namespace PrintPal.App;

public partial class App : Application
{
    public const string SmokeTestArg = "--smoke-test";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --smoke-test: open the real window on throwaway storage, then exit. CI runs this on
        // Windows so a XAML or binding-time startup failure fails the build instead of a user.
        bool smoke = e.Args.Contains(SmokeTestArg);
        string? dataDir = smoke ? Directory.CreateTempSubdirectory("printpal-smoke-").FullName : null;

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            if (smoke)
            {
                Console.Error.WriteLine(args.Exception);
                Shutdown(1);
                return;
            }
            MessageBox.Show(args.Exception.Message, "PrintPal", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        // Composition root: the only place that knows about both Core and the Windows services.
        var store = new ConfigStore(dataDir);
        var env = new AppEnvironment(store.Load().Clamped(), store, new LabelPipeline(), new HistoryStore(dataDir),
            new WpfFileDialogService(), new WindowsPrinterService(), new WpfClipboardService(), new WpfDispatcher());
        var main = new MainViewModel(env);

        var window = new MainWindow { DataContext = main };
        if (smoke) window.ContentRendered += (_, _) => Shutdown(0);
        window.Show();
        if (smoke) return;

        if (e.Args.Length > 0 && File.Exists(e.Args[0]))
            _ = main.Label.OpenAsync(e.Args[0]);
    }
}

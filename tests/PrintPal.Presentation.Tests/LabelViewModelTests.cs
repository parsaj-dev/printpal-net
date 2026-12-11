using PrintPal.Core.Shipping;
using PrintPal.Presentation.ViewModels;

namespace PrintPal.Presentation.Tests;

public class LabelViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Opening_a_label_populates_labels_confidence_and_carrier()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());

        var item = Assert.Single(vm.Labels);
        Assert.Same(item, vm.SelectedLabel);
        Assert.True(vm.HasLabels);
        Assert.NotNull(vm.PreviewImage);
        Assert.True(vm.Confidence > 0.5, vm.ConfidenceText);
        Assert.EndsWith("%", vm.ConfidenceText);
        Assert.Equal("UPS", vm.Carrier);
        Assert.Equal("1Z999AA10123456784", vm.Tracking);
        Assert.Equal(PageKind.Label, vm.Kind);
        Assert.False(vm.IsBusy);
        Assert.True(vm.PrintCommand.CanExecute(null));
    }

    [Fact]
    public async Task Open_command_uses_the_file_dialog_and_paste_uses_the_clipboard()
    {
        var vm = new LabelViewModel(_app.Env);
        _app.Files.Picks.Add(_app.LabelPdf("a.pdf"));
        await vm.OpenFilesCommand.ExecuteAsync(null);
        Assert.Contains("a.pdf", vm.SelectedLabel!.Title);

        _app.Clipboard.Paths.Add(_app.LabelPdf("b.pdf"));
        await vm.PasteCommand.ExecuteAsync(null);
        Assert.Contains("b.pdf", vm.SelectedLabel!.Title);
    }

    [Fact]
    public async Task Paste_with_an_empty_clipboard_says_so()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.PasteCommand.ExecuteAsync(null);
        Assert.Empty(vm.Labels);
        Assert.Contains("Nothing to paste", vm.StatusMessage);
    }

    [Fact]
    public async Task Unreadable_file_reports_an_error_and_clears_busy()
    {
        var bad = Path.Combine(_app.Dir, "bad.pdf");
        File.WriteAllText(bad, "nope");
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(bad);
        Assert.Empty(vm.Labels);
        Assert.Contains("Could not read", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Print_sends_the_selected_printer_copies_and_layout_and_logs_history()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());
        vm.SelectedPrinter = "Laser";
        vm.Copies = 3;
        var printed = 0;
        vm.Printed += (_, _) => printed++;

        await vm.PrintCommand.ExecuteAsync(null);

        var call = Assert.Single(_app.Printers.Calls);
        Assert.Equal(("Laser", 3), (call.Printer, call.Copies));
        Assert.NotNull(call.Layout);
        Assert.True(call.W > 0 && call.H > 0);
        Assert.Equal(1, printed);
        Assert.Equal("Laser", _app.Config.Printer); // the choice is remembered
        var entry = Assert.Single(_app.Env.History.Recent());
        Assert.Equal(("Laser", 3, "UPS"), (entry.Printer, entry.Copies, entry.Carrier));
    }

    [Fact]
    public async Task Smart_routing_sends_labels_to_thermal_and_documents_to_paper()
    {
        _app.Config.ThermalPrinter = "Thermal";
        _app.Config.PaperPrinter = "Laser";
        var vm = new LabelViewModel(_app.Env) { SmartRouting = true };
        Assert.True(vm.RoutingAvailable);

        await vm.OpenAsync(_app.LabelPdf());
        Assert.Contains("thermal", vm.RoutingDescription);
        await vm.PrintCommand.ExecuteAsync(null);

        await vm.OpenAsync(_app.SlipPdf());
        Assert.Equal(PageKind.Document, vm.Kind);
        await vm.PrintCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "Thermal", "Laser" }, _app.Printers.Calls.Select(c => c.Printer));
        Assert.NotNull(_app.Printers.Calls[0].Layout);
        Assert.Null(_app.Printers.Calls[1].Layout); // documents fill the page
        Assert.True(_app.Printers.Calls[1].W > _app.Printers.Calls[0].W); // full Letter page vs the crop
    }

    [Fact]
    public async Task Routing_off_ignores_the_configured_targets()
    {
        _app.Config.ThermalPrinter = "Thermal";
        _app.Config.PaperPrinter = "Laser";
        var vm = new LabelViewModel(_app.Env) { SelectedPrinter = "Laser" };
        await vm.OpenAsync(_app.LabelPdf());
        await vm.PrintCommand.ExecuteAsync(null);
        Assert.Equal("Laser", _app.Printers.Calls.Single().Printer);
    }

    [Fact]
    public async Task Print_failure_is_reported_and_not_logged()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());
        _app.Printers.FailNext = 1;
        await vm.PrintCommand.ExecuteAsync(null);
        Assert.Contains("printer offline", vm.StatusMessage);
        Assert.Empty(_app.Env.History.Recent());
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Rotate_swaps_the_preview_dimensions_and_close_clears()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());
        var (w, h) = (vm.PreviewImage!.Width, vm.PreviewImage.Height);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.RotateCommand.Execute(null);
        Assert.Contains(nameof(LabelViewModel.PreviewImage), changed);
        Assert.Equal((h, w), (vm.PreviewImage!.Width, vm.PreviewImage.Height));

        vm.CloseCommand.Execute(null);
        Assert.Empty(vm.Labels);
        Assert.Null(vm.SelectedLabel);
        Assert.Null(vm.PreviewImage);
        Assert.False(vm.PrintCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_png_writes_the_cropped_label()
    {
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());
        _app.Files.SavePath = Path.Combine(_app.Dir, "out.png");
        await vm.SavePngCommand.ExecuteAsync(null);
        using var bmp = SkiaSharp.SKBitmap.Decode(_app.Files.SavePath);
        Assert.NotNull(bmp);
        Assert.True(bmp.Width > 100);
    }

    [Fact]
    public async Task Auto_print_prints_a_confident_single_label_on_open()
    {
        _app.Config.AutoPrint = true;
        _app.Config.AutoPrintMinConfidence = 0.5;
        var vm = new LabelViewModel(_app.Env);
        await vm.OpenAsync(_app.LabelPdf());
        Assert.Single(_app.Printers.Calls);
    }

    [Fact]
    public void Copies_are_clamped_and_written_to_config()
    {
        var vm = new LabelViewModel(_app.Env) { Copies = 500 };
        Assert.Equal(99, vm.Copies);
        Assert.Equal(99, _app.Config.Copies);
        vm.Copies = 0;
        Assert.Equal(1, vm.Copies);
    }
}

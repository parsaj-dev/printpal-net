using PrintPal.Core.Configuration;
using PrintPal.Core.Queue;
using PrintPal.Presentation.ViewModels;

namespace PrintPal.Presentation.Tests;

public class QueueViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Add_then_print_all_marks_items_done_and_prints_each()
    {
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { _app.LabelPdf("a.pdf"), _app.LabelPdf("b.pdf") });
        Assert.Equal(2, vm.Items.Count);
        Assert.All(vm.Items, r => Assert.Equal(ItemStatus.Queued, r.Status));
        Assert.Contains("2 queued", vm.Summary);

        await vm.PrintAllCommand.ExecuteAsync(null);

        Assert.All(vm.Items, r => Assert.Equal(ItemStatus.Done, r.Status));
        Assert.Equal(2, _app.Printers.Calls.Count);
        Assert.Equal("Thermal", vm.Items[0].Printer);
        Assert.Contains("2 done", vm.Summary);
        Assert.Equal(2, _app.Env.History.Count());
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Failed_item_can_be_retried()
    {
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { _app.LabelPdf("a.pdf") });
        _app.Printers.FailNext = 1;
        await vm.PrintAllCommand.ExecuteAsync(null);

        var row = Assert.Single(vm.Items);
        Assert.Equal(ItemStatus.Failed, row.Status);
        Assert.Contains("printer offline", row.Error);
        Assert.True(row.CanRetry);
        Assert.Equal(1, row.Retries);

        await vm.RetryFailedCommand.ExecuteAsync(null);
        Assert.Equal(ItemStatus.Done, row.Status);
        Assert.Null(row.Error);
        Assert.Single(_app.Printers.Calls);
    }

    [Fact]
    public async Task Single_item_retry_command_reprints()
    {
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { _app.LabelPdf() });
        _app.Printers.FailNext = 1;
        await vm.PrintAllCommand.ExecuteAsync(null);
        await vm.RetryCommand.ExecuteAsync(vm.Items[0]);
        Assert.Equal(ItemStatus.Done, vm.Items[0].Status);
    }

    [Fact]
    public async Task Unreadable_file_shows_as_a_failed_row_without_a_retry()
    {
        var bad = Path.Combine(_app.Dir, "bad.pdf");
        File.WriteAllText(bad, "nope");
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { bad });
        var row = Assert.Single(vm.Items);
        Assert.Equal(ItemStatus.Failed, row.Status);
        Assert.False(row.CanRetry);
        Assert.Contains("Could not read", row.Detail);
    }

    [Fact]
    public async Task Remove_and_clear_empty_the_list()
    {
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { _app.LabelPdf("a.pdf"), _app.LabelPdf("b.pdf") });
        vm.RemoveCommand.Execute(vm.Items[0]);
        Assert.Single(vm.Items);
        vm.ClearCommand.Execute(null);
        Assert.Empty(vm.Items);
        Assert.Equal("Queue is empty.", vm.Summary);
    }

    [Fact]
    public async Task Routing_applies_when_enabled_and_targets_differ()
    {
        _app.Config.SmartRouting = true;
        _app.Config.ThermalPrinter = "Thermal";
        _app.Config.PaperPrinter = "Laser";
        var vm = new QueueViewModel(_app.Env);
        await vm.AddAsync(new[] { _app.LabelPdf(), _app.SlipPdf() });
        await vm.PrintAllCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "Thermal", "Laser" }, _app.Printers.Calls.Select(c => c.Printer));
    }
}

public class HistoryViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private async Task<MainViewModel> PrintOne()
    {
        var main = new MainViewModel(_app.Env);
        await main.Label.OpenAsync(_app.LabelPdf());
        main.Label.Copies = 2;
        await main.Label.PrintCommand.ExecuteAsync(null);
        return main;
    }

    [Fact]
    public async Task Printing_refreshes_history_and_reprint_uses_the_stored_printer_and_copies()
    {
        var main = await PrintOne();
        var item = Assert.Single(main.History.Entries);
        Assert.Equal("UPS", item.Entry.Carrier);
        Assert.NotNull(item.Thumbnail);
        Assert.Contains("1Z999AA10123456784", item.Detail);

        await main.History.ReprintCommand.ExecuteAsync(item);
        Assert.Equal(2, _app.Printers.Calls.Count);
        Assert.Equal(("Thermal", 2), (_app.Printers.Calls[1].Printer, _app.Printers.Calls[1].Copies));
        Assert.Contains("Reprinted", main.History.StatusMessage);
    }

    [Fact]
    public async Task Reprint_last_and_delete_and_clear()
    {
        var main = await PrintOne();
        await main.ReprintLastCommand.ExecuteAsync(null);
        Assert.Equal(2, _app.Printers.Calls.Count);

        main.History.DeleteCommand.Execute(main.History.Entries[0]);
        Assert.Empty(main.History.Entries);
        Assert.False(main.History.HasEntries);
        Assert.False(main.History.ReprintLastCommand.CanExecute(null));
    }

    [Fact]
    public async Task Reprint_of_a_missing_image_reports_instead_of_throwing()
    {
        var main = await PrintOne();
        foreach (var f in Directory.GetFiles(_app.Env.History.ImageDirectory)) File.Delete(f);
        await main.History.ReprintCommand.ExecuteAsync(main.History.Entries[0]);
        Assert.Contains("Reprint failed", main.History.StatusMessage);
        Assert.Single(_app.Printers.Calls);
    }
}

public class StickersViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public void Defaults_from_config_and_page_size_drive_the_strip_count()
    {
        _app.Config.StickerPrefix = "TAG";
        var vm = new StickersViewModel(_app.Env);
        Assert.Equal("TAG", vm.Prefix);
        Assert.Equal(23, vm.Count); // fallback 4x6 page
        Assert.NotNull(vm.Preview);

        _app.Printers.Pages["Laser"] = (4.0, 6.75); // doc-tab page: only the top 6 in is used
        vm.SelectedPrinter = "Laser";
        Assert.Equal(23, vm.MaxCount);
        Assert.Contains("tab left blank", vm.PageHint);
    }

    [Fact]
    public void Preview_updates_when_inputs_change()
    {
        var vm = new StickersViewModel(_app.Env);
        var first = vm.Preview;
        Assert.NotNull(first);
        Assert.Equal(vm.Count, vm.Texts().Count);

        vm.Prefix = "XYZ";
        Assert.NotSame(first, vm.Preview);
        Assert.All(vm.Texts(), t => Assert.StartsWith("XYZ ", t));

        var second = vm.Preview;
        vm.DateA = new DateTime(2026, 12, 4);
        Assert.NotSame(second, vm.Preview);
        Assert.Contains("12/04", vm.Texts()[0]);

        var third = vm.Preview;
        vm.CutGuides = !vm.CutGuides;
        Assert.NotSame(third, vm.Preview);
    }

    [Fact]
    public void Two_dates_split_the_strips()
    {
        var vm = new StickersViewModel(_app.Env)
        {
            Prefix = "TAG", DateA = new DateTime(2026, 12, 4), DateB = new DateTime(2026, 12, 5),
            UseSecondDate = true, Count = 10, CountA = 4,
        };
        var texts = vm.Texts();
        Assert.Equal(10, texts.Count);
        Assert.Equal(4, texts.Count(t => t == "TAG 12/04"));
        Assert.Equal(6, texts.Count(t => t == "TAG 12/05"));
        Assert.Equal("4 × 12/04 · 6 × 12/05", vm.SplitSummary);

        vm.Count = 9999; // clamped to what fits
        Assert.Equal(vm.MaxCount, vm.Count);
    }

    [Fact]
    public async Task Print_renders_at_print_dpi_and_sends_to_the_printer()
    {
        _app.Printers.Pages["Thermal"] = (4.0, 6.0);
        var vm = new StickersViewModel(_app.Env) { SelectedPrinter = "Thermal", Copies = 2 };
        await vm.PrintCommand.ExecuteAsync(null);
        var call = Assert.Single(_app.Printers.Calls);
        Assert.Equal(("Thermal", 2, 1200, 1800), (call.Printer, call.Copies, call.W, call.H));
        Assert.Null(call.Layout);
    }

    [Fact]
    public void Prefix_and_guides_are_saved_to_config()
    {
        var vm = new StickersViewModel(_app.Env) { Prefix = "ABC", CutGuides = false };
        var loaded = _app.Env.ConfigStore.Load();
        Assert.Equal("ABC", loaded.StickerPrefix);
        Assert.False(loaded.StickerCutGuides);
    }
}

public class SettingsViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public void Save_round_trips_through_the_config_file_and_clamps()
    {
        var vm = new SettingsViewModel(_app.Env)
        {
            Printer = "Laser", ThermalPrinter = "Thermal", PaperPrinter = "Laser", SmartRouting = true,
            Copies = 3, ScaleMode = "percent", ScalePercent = 85, Position = "top-left", OffsetXIn = 0.25,
            AutoPrint = true, DarkMode = true, DetectDpi = 9999,
        };
        var saved = 0;
        vm.Saved += (_, _) => saved++;
        vm.SaveCommand.Execute(null);

        Assert.Equal(1, saved);
        Assert.Equal("Settings saved.", vm.StatusMessage);
        Assert.Equal(400, vm.DetectDpi); // shows what was kept
        var loaded = _app.Env.ConfigStore.Load();
        Assert.Equal(("Laser", "Thermal", "Laser", true, 3), (loaded.Printer, loaded.ThermalPrinter, loaded.PaperPrinter, loaded.SmartRouting, loaded.Copies));
        Assert.Equal(("percent", 85.0, "top-left", 0.25), (loaded.ScaleMode, loaded.ScalePercent, loaded.Position, loaded.OffsetXIn));
        Assert.True(loaded.AutoPrint && loaded.DarkMode);
        Assert.Equal(400, loaded.DetectDpi);
        Assert.Equal("Laser", _app.Config.Printer); // applied to the live config too
    }

    [Fact]
    public void Load_discards_unsaved_edits_and_reset_loads_defaults()
    {
        _app.Config.Copies = 4;
        var vm = new SettingsViewModel(_app.Env) { Copies = 9 };
        vm.LoadCommand.Execute(null);
        Assert.Equal(4, vm.Copies);
        vm.ResetToDefaultsCommand.Execute(null);
        Assert.Equal(new AppConfig().Copies, vm.Copies);
        Assert.Equal(4, _app.Config.Copies); // not applied until Save
    }

    [Fact]
    public void Saving_reloads_the_label_tab_printer_list()
    {
        var main = new MainViewModel(_app.Env);
        main.Settings.Printer = "Laser";
        main.Settings.SaveCommand.Execute(null);
        Assert.Equal("Laser", main.Label.SelectedPrinter);
    }
}

public class MainViewModelTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Dropping_one_file_opens_it_and_several_go_to_the_queue()
    {
        var main = new MainViewModel(_app.Env) { SelectedTabIndex = MainViewModel.SettingsTab };
        await main.HandleDropAsync(new[] { _app.LabelPdf("one.pdf") });
        Assert.Equal(MainViewModel.LabelTab, main.SelectedTabIndex);
        Assert.Single(main.Label.Labels);

        await main.HandleDropAsync(new[] { _app.LabelPdf("a.pdf"), _app.LabelPdf("b.pdf") });
        Assert.Equal(MainViewModel.QueueTab, main.SelectedTabIndex);
        Assert.Equal(2, main.Queue.Items.Count);
    }

    [Fact]
    public async Task Ctrl_commands_open_paste_and_print_on_the_right_tab()
    {
        var main = new MainViewModel(_app.Env) { SelectedTabIndex = MainViewModel.HistoryTab };
        _app.Clipboard.Paths.Add(_app.LabelPdf());
        await main.PasteCommand.ExecuteAsync(null);
        Assert.Equal(MainViewModel.LabelTab, main.SelectedTabIndex);

        await main.PrintCommand.ExecuteAsync(null);
        Assert.Single(_app.Printers.Calls);

        await main.ReprintLastCommand.ExecuteAsync(null);
        Assert.Equal(2, _app.Printers.Calls.Count);
    }
}

using PrintPal.Core.Configuration;
using PrintPal.Core.Shipping;

namespace PrintPal.Core.Tests.Shipping;

public class RoutingTests
{
    private static AppConfig Cfg(string printer = "Label Printer", string thermal = "", string paper = "", bool smart = false) =>
        new() { Printer = printer, ThermalPrinter = thermal, PaperPrinter = paper, SmartRouting = smart };

    [Fact]
    public void Routing_off_always_selected_printer()
    {
        var c = Cfg("Sel", "Thermal", "Paper");
        Assert.Equal("Sel", Router.PrinterFor(PageKind.Label, c, false).Printer);
        Assert.Equal("Sel", Router.PrinterFor(PageKind.Document, c, false).Printer);
    }

    [Fact]
    public void Routing_on_splits_by_kind()
    {
        var c = Cfg("Sel", "Thermal", "Paper");
        Assert.Equal("Thermal", Router.PrinterFor(PageKind.Label, c, true).Printer);
        Assert.Equal("Paper", Router.PrinterFor(PageKind.Document, c, true).Printer);
    }

    [Fact]
    public void Falls_back_to_selected_when_unset()
    {
        var c = Cfg("Sel");
        Assert.Equal("Sel", Router.PrinterFor(PageKind.Label, c, true).Printer);
        Assert.Equal("Sel", Router.PrinterFor(PageKind.Document, c, true).Printer);
    }

    [Fact]
    public void Unknown_kind_goes_to_selected_printer() =>
        Assert.Equal("Sel", Router.PrinterFor("mystery", Cfg("Sel", "T", "P"), true).Printer);

    [Fact]
    public void Available_only_when_targets_differ()
    {
        Assert.True(Router.RoutingAvailable(Cfg(thermal: "A", paper: "B")));
        Assert.False(Router.RoutingAvailable(Cfg("A")));
    }

    [Fact]
    public void Documents_routed_to_paper_print_full_page()
    {
        var c = Cfg("Sel", "Thermal", "Paper");
        Assert.True(Router.PrinterFor(PageKind.Document, c, true).FullPage);
        Assert.False(Router.PrinterFor(PageKind.Label, c, true).FullPage);
        Assert.False(Router.PrinterFor(PageKind.Document, c, false).FullPage);
        Assert.False(Router.PrinterFor(PageKind.Document, Cfg("Sel"), true).FullPage);
    }

    [Fact]
    public void Active_needs_opt_in_and_two_printers()
    {
        Assert.True(Router.RoutingActive(Cfg(thermal: "A", paper: "B", smart: true)));
        Assert.False(Router.RoutingActive(Cfg(thermal: "A", paper: "B", smart: false)));
        Assert.False(Router.RoutingActive(Cfg("A", smart: true)));
    }
}

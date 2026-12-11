using PrintPal.Core.Configuration;

namespace PrintPal.Core.Shipping;

/// <summary>Page kinds the router understands (same values as the detector's KIND_*).</summary>
public static class PageKind
{
    public const string Label = "label";
    public const string Document = "document";
}

/// <summary>Where a page goes. <paramref name="FullPage"/> = print the whole page, not the crop.</summary>
public sealed record RoutingDecision(string Printer, string Reason, bool FullPage = false);

/// <summary>Smart routing by page type -- strictly opt-in. Pure decision logic.</summary>
public static class Router
{
    public static RoutingDecision PrinterFor(string kind, AppConfig config, bool routingEnabled)
    {
        if (!routingEnabled)
            return new RoutingDecision(config.Printer, "selected printer");

        var thermal = Or(config.ThermalPrinter, config.Printer);
        var paper = Or(config.PaperPrinter, config.Printer);

        if (kind == PageKind.Document)
            return new RoutingDecision(paper, "paper (document)", FullPage: paper != thermal);
        if (kind == PageKind.Label)
            return new RoutingDecision(thermal, "thermal (label)");
        return new RoutingDecision(config.Printer, "selected printer");
    }

    /// <summary>True only when the two targets differ.</summary>
    public static bool RoutingAvailable(AppConfig config)
    {
        var thermal = Or(config.ThermalPrinter, config.Printer);
        var paper = Or(config.PaperPrinter, config.Printer);
        return thermal.Length > 0 && paper.Length > 0 && thermal != paper;
    }

    /// <summary>The user switched routing on and it can actually do something.</summary>
    public static bool RoutingActive(AppConfig config) => config.SmartRouting && RoutingAvailable(config);

    private static string Or(string a, string b) => a.Length > 0 ? a : b;
}

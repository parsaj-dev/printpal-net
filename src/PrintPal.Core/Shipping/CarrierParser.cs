using System.Globalization;
using System.Text.RegularExpressions;

namespace PrintPal.Core.Shipping;

public static class Carriers
{
    public const string Ups = "UPS";
    public const string Usps = "USPS";
    public const string FedEx = "FedEx";
    public const string Dhl = "DHL";
    public const string CanadaPost = "Canada Post";
    public const string Purolator = "Purolator";
    public const string Unknown = "Unknown";
}

/// <summary>A recognised carrier (or <see cref="Carriers.Unknown"/>) and its tracking number.</summary>
public sealed record Shipment(string Carrier, string? Tracking);

/// <summary>Best-effort carrier + tracking-number recognition from barcode payloads.</summary>
public static class CarrierParser
{
    private static readonly (string Carrier, Regex Pattern)[] Patterns =
    {
        (Carriers.Ups, new Regex(@"\b(1Z[0-9A-Z]{16})\b", RegexOptions.Compiled)),
        (Carriers.Usps, new Regex(@"\b(9[1-5]\d{18,24})\b", RegexOptions.Compiled)),
        (Carriers.Usps, new Regex(@"\b([A-Z]{2}\d{9}US)\b", RegexOptions.Compiled)),
        (Carriers.FedEx, new Regex(@"\b(96\d{20})\b", RegexOptions.Compiled)),
        (Carriers.Dhl, new Regex(@"\b(JJD\d{15,20}|JD\d{15,18})\b", RegexOptions.Compiled)),
        (Carriers.CanadaPost, new Regex(@"\b(\d{16})\b", RegexOptions.Compiled)),
        (Carriers.FedEx, new Regex(@"\b(\d{15}|\d{12})\b", RegexOptions.Compiled)),
    };

    /// <summary>Drop control chars / separators (Python str.isprintable) and trim.</summary>
    public static string Clean(string payload)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in payload.Trim())
            if (IsPrintable(ch)) sb.Append(ch);
        return sb.ToString().Trim();
    }

    private static bool IsPrintable(char ch)
    {
        if (ch == ' ') return true;
        return CharUnicodeInfo.GetUnicodeCategory(ch) switch
        {
            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.SpaceSeparator => false,
            _ => true,
        };
    }

    /// <summary>FedEx Express 12-digit check digit (weights 1,3,7 from the right).</summary>
    public static bool FedExCheckOk(string num)
    {
        var weights = new[] { 1, 3, 7 };
        var total = 0;
        for (var i = 0; i < 11; i++)
            total += (num[10 - i] - '0') * weights[i % 3];
        return total % 11 % 10 == num[11] - '0';
    }

    private static bool AllAsciiDigits(string s) => s.All(c => c is >= '0' and <= '9');

    private static Shipment? Parse34(string payload)
    {
        if (payload.Length != 34 || !AllAsciiDigits(payload)) return null;
        var last12 = payload[^12..];
        if (FedExCheckOk(last12)) return new Shipment(Carriers.FedEx, last12);
        return new Shipment(Carriers.Purolator, payload.Substring(11, 12));
    }

    /// <summary>
    /// The carrier + tracking number recognised from decoded barcodes, most specific first;
    /// falls back to (Unknown, shortest non-empty payload) so nothing is silently lost.
    /// </summary>
    public static Shipment Parse(IEnumerable<string?> payloads)
    {
        var cleaned = payloads
            .Where(p => !string.IsNullOrEmpty(p) && p.Trim().Length > 0)
            .Select(p => Clean(p!))
            .ToList();

        foreach (var payload in cleaned)
        {
            var hit = Parse34(payload);
            if (hit is not null) return hit;
        }
        foreach (var (carrier, pattern) in Patterns)
            foreach (var payload in cleaned)
            {
                var m = pattern.Match(payload);
                if (m.Success) return new Shipment(carrier, m.Groups[1].Value);
            }
        if (cleaned.Count > 0)
        {
            var raw = cleaned[0];
            foreach (var c in cleaned) if (c.Length < raw.Length) raw = c;
            return new Shipment(Carriers.Unknown, raw);
        }
        return new Shipment(Carriers.Unknown, null);
    }
}

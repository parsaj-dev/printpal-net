using PrintPal.Core.Shipping;

namespace PrintPal.Core.Tests.Shipping;

public class CarrierTests
{
    [Theory]
    [InlineData("1Z999AA10123456784", "UPS", "1Z999AA10123456784")]
    [InlineData("9400111899223818110794", "USPS", "9400111899223818110794")]
    [InlineData("EA123456789US", "USPS", "EA123456789US")]
    [InlineData("794658123456", "FedEx", "794658123456")]
    [InlineData("some prefix 1Z12345E0305271640 trailing", "UPS", "1Z12345E0305271640")]
    [InlineData("ABC-XYZ-ORDER", "Unknown", "ABC-XYZ-ORDER")]
    [InlineData("2099241341640371430100877039461820", "FedEx", "877039461820")]
    [InlineData("0810831279452075400376901000102020", "Purolator", "520754003769")]
    public void Recognises(string payload, string carrier, string tracking)
    {
        var s = CarrierParser.Parse(new[] { payload });
        Assert.Equal(carrier, s.Carrier);
        Assert.Equal(tracking, s.Tracking);
    }

    [Fact]
    public void Empty()
    {
        var s = CarrierParser.Parse(Array.Empty<string>());
        Assert.Equal(Carriers.Unknown, s.Carrier);
        Assert.Null(s.Tracking);
    }

    [Fact]
    public void Blank_payloads_are_ignored_and_control_chars_stripped()
    {
        var s = CarrierParser.Parse(new[] { "", "   ", "\u001d1Z999AA10123456784\u001e" });
        Assert.Equal(("UPS", "1Z999AA10123456784"), (s.Carrier, s.Tracking));
    }

    [Fact]
    public void Unknown_keeps_shortest_payload() =>
        Assert.Equal("ab", CarrierParser.Parse(new[] { "abcdef", "ab", "xyz" }).Tracking);

    [Fact]
    public void Other_carriers()
    {
        Assert.Equal("DHL", CarrierParser.Parse(new[] { "JD014600003123456" }).Carrier);
        Assert.Equal("Canada Post", CarrierParser.Parse(new[] { "1234567890123456" }).Carrier);
    }
}

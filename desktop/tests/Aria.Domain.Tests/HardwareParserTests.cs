using Aria.Domain.Hardware;
using FluentAssertions;
using Xunit;

namespace Aria.Domain.Tests;

public sealed class HardwareParserTests
{
    [Fact]
    public void ParseBarcode_HandlesStandardAndWeightedScaleBarcodes()
    {
        var standard = BarcodeAndScaleParser.ParseBarcode("6260123456789");
        standard.IsWeighted.Should().BeFalse();
        standard.ItemCode.Should().Be("6260123456789");

        // Prefix 21 + item 00123 + weight 01250g (1.250 kg) + check digit 5
        var weighted = BarcodeAndScaleParser.ParseBarcode("۲۱۰۰۱۲۳۰۱۲۵۰۵");
        weighted.IsWeighted.Should().BeTrue();
        weighted.ItemCode.Should().Be("00123");
        weighted.WeightKg.Should().Be(1.250m);
    }

    [Fact]
    public void ParseScaleWeightKg_ParsesKgAndGramFrames()
    {
        BarcodeAndScaleParser.ParseScaleWeightKg("ST,GS,+  1.250kg").Should().Be(1.250m);
        BarcodeAndScaleParser.ParseScaleWeightKg("W:450g").Should().Be(0.450m);
    }
}

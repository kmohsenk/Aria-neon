using Aria.Domain.Exceptions;
using Aria.Domain.Pricing;
using FluentAssertions;
using Xunit;

namespace Aria.Domain.Tests;

public sealed class PricingAndSplitBillTests
{
    [Fact]
    public void OrderPriceCalculator_ExclusiveVatWithMixedTaxableAndExemptItems()
    {
        var input = new OrderPricingInput(
            Lines:
            [
                new PricingLineInput(1, "کباب کوبیده", 2m, 2_000_000, 0, 0, IsTaxable: true, TaxRateOverride: null),   // 4,000,000
                new PricingLineInput(2, "آب معدنی", 2m, 150_000, 0, 0, IsTaxable: false, TaxRateOverride: null)       // 300,000 (exempt)
            ],
            OrderDiscountType: DiscountType.Fixed,
            OrderDiscountValue: 300_000,
            OrderDiscountPercent: 0,
            ServiceChargeRate: 0,
            TaxEnabled: true,
            TaxMode: TaxMode.Exclusive,
            GlobalTaxRate: 10m,
            TaxOnServiceCharge: false,
            DeliveryFee: 0,
            TipAmount: 0,
            RoundingMode: RoundingMode.None);

        var res = OrderPriceCalculator.Calculate(input);
        res.Subtotal.Should().Be(4_300_000);
        res.OrderDiscountAmount.Should().Be(300_000);
        res.AfterDiscount.Should().Be(4_000_000);
        // Only kebab line is taxed; water line has 0 tax
        res.Lines[1].TaxAmount.Should().Be(0);
        res.Lines[0].TaxAmount.Should().BeGreaterThan(0);
        res.TotalAmount.Should().Be(res.AfterDiscount + res.TaxAmount);
    }

    [Fact]
    public void OrderPriceCalculator_InclusiveVatExtractsTaxWithoutInflatingTotal()
    {
        var input = new OrderPricingInput(
            Lines: [new PricingLineInput(1, "پیتزا مخصوص", 1m, 3_300_000, 0, 0, true, null)],
            OrderDiscountType: DiscountType.Fixed,
            OrderDiscountValue: 0,
            OrderDiscountPercent: 0,
            ServiceChargeRate: 0,
            TaxEnabled: true,
            TaxMode: TaxMode.Inclusive,
            GlobalTaxRate: 10m,
            TaxOnServiceCharge: false,
            DeliveryFee: 0,
            TipAmount: 0,
            RoundingMode: RoundingMode.None);

        var res = OrderPriceCalculator.Calculate(input);
        res.TaxAmount.Should().Be(300_000); // 3,300,000 * 10 / 110
        res.TotalAmount.Should().Be(3_300_000);
    }

    [Fact]
    public void SplitBill_ByItemAndSharedAcrossPrimeDenominators_ZeroDriftInvariant()
    {
        var order = OrderPriceCalculator.Calculate(new OrderPricingInput(
            Lines:
            [
                new PricingLineInput(1, "چلوکباب", 3m, 2_500_000, 0, 0, true, null),
                new PricingLineInput(2, "سالاد سزار", 1m, 1_000_000, 0, 0, true, null),
                new PricingLineInput(3, "قلیان", 1m, 1_500_000, 0, 0, true, null)
            ],
            OrderDiscountType: DiscountType.Percent,
            OrderDiscountValue: 0,
            OrderDiscountPercent: 7.5m,
            ServiceChargeRate: 10m,
            TaxEnabled: true,
            TaxMode: TaxMode.Exclusive,
            GlobalTaxRate: 10m,
            TaxOnServiceCharge: false,
            DeliveryFee: 0,
            TipAmount: 250_000,
            RoundingMode: RoundingMode.None));

        var split = SplitBillCalculator.Calculate(new SplitBillRequestInput(
            SplitMode.ByItemAndShared,
            order,
            Groups:
            [
                new SplitGroupDefinitionInput("نفر ۱", [new(1, 1)]),
                new SplitGroupDefinitionInput("نفر ۲", [new(1, 1)]),
                new SplitGroupDefinitionInput("نفر ۳", [new(1, 1)])
            ],
            SharedItems:
            [
                new SplitSharedItemInput(2, 1, null),        // salad shared by all 3
                new SplitSharedItemInput(3, 1, [0, 1])       // hookah shared only by Person 1 & 2
            ]));

        split.Groups.Should().HaveCount(3);
        split.Groups.Sum(g => g.FinalTotal).Should().Be(order.TotalAmount);
        // Person 1 & 2 paid for hookah so their share is larger than Person 3
        split.Groups[0].FinalTotal.Should().BeGreaterThan(split.Groups[2].FinalTotal);
    }

    [Theory]
    [InlineData(1_000_000, 3)]
    [InlineData(1_000_000, 7)]
    [InlineData(9_876_543, 11)]
    public void SplitBill_EqualSplit_IndivisibleAmountsHaveZeroDrift(long price, int people)
    {
        var order = OrderPriceCalculator.Calculate(new OrderPricingInput(
            Lines: [new PricingLineInput(1, "سفارش", 1m, price, 0, 0, true, null)],
            OrderDiscountType: DiscountType.Fixed,
            OrderDiscountValue: 0,
            OrderDiscountPercent: 0,
            ServiceChargeRate: 0,
            TaxEnabled: true,
            TaxMode: TaxMode.Exclusive,
            GlobalTaxRate: 10m,
            TaxOnServiceCharge: false,
            DeliveryFee: 0,
            TipAmount: 0,
            RoundingMode: RoundingMode.None));

        var groups = Enumerable.Range(1, people).Select(i => new SplitGroupDefinitionInput($"نفر {i}")).ToList();
        var split = SplitBillCalculator.Calculate(new SplitBillRequestInput(SplitMode.Equal, order, groups));

        split.Groups.Sum(g => g.FinalTotal).Should().Be(order.TotalAmount);
        var min = split.Groups.Min(g => g.FinalTotal);
        var max = split.Groups.Max(g => g.FinalTotal);
        (max - min).Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void SplitBill_RejectsUnassignedItems()
    {
        var order = OrderPriceCalculator.Calculate(new OrderPricingInput(
            Lines: [new PricingLineInput(1, "برگر", 2m, 1_500_000, 0, 0, true, null)],
            OrderDiscountType: DiscountType.Fixed, 0, 0, 0, true, TaxMode.Exclusive, 10m, false, 0, 0, RoundingMode.None));

        var act = () => SplitBillCalculator.Calculate(new SplitBillRequestInput(
            SplitMode.ByItemAndShared,
            order,
            Groups:
            [
                new SplitGroupDefinitionInput("نفر ۱", [new(1, 1)]),
                new SplitGroupDefinitionInput("نفر ۲", [])
            ]));

        act.Should().Throw<AriaDomainException>().Which.Code.Should().Be("SPLIT_UNASSIGNED_ITEMS");
    }
}

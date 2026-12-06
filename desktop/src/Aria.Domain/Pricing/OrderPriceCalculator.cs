namespace Aria.Domain.Pricing;

public enum DiscountType
{
    Fixed = 1,
    Percent = 2,
    Coupon = 3
}

public enum TaxMode
{
    Exclusive = 1,
    Inclusive = 2
}

public enum RoundingMode
{
    None = 0,
    Nearest1000Rial = 1000,
    Nearest5000Rial = 5000,
    Nearest10000Rial = 10000
}

public sealed record PricingLineInput(
    long LineId,
    string Name,
    decimal Quantity,
    long UnitPrice,
    long AddonsUnitTotal,
    long LineDiscountAmount,
    bool IsTaxable,
    decimal? TaxRateOverride);

public sealed record OrderPricingInput(
    IReadOnlyList<PricingLineInput> Lines,
    DiscountType OrderDiscountType,
    long OrderDiscountValue, // Rial if Fixed/Coupon; percent * 100 or whole percent? Use OrderDiscountPercent for Percent
    decimal OrderDiscountPercent,
    decimal ServiceChargeRate,
    bool TaxEnabled,
    TaxMode TaxMode,
    decimal GlobalTaxRate,
    bool TaxOnServiceCharge,
    long DeliveryFee,
    long TipAmount,
    RoundingMode RoundingMode);

public sealed record PricedLineResult(
    long LineId,
    string Name,
    decimal Quantity,
    long EffectiveUnitPrice,
    long LineGross,
    long LineDiscount,
    long LineNet,
    long OrderDiscountShare,
    long TaxableBase,
    bool IsTaxable,
    decimal EffectiveTaxRate,
    long TaxAmount);

public sealed record OrderPricingResult(
    IReadOnlyList<PricedLineResult> Lines,
    long Subtotal,
    long ItemDiscountTotal,
    long OrderDiscountAmount,
    long AfterDiscount,
    long ServiceChargeAmount,
    long TaxAmount,
    long DeliveryFee,
    long TipAmount,
    long RoundingAdjustment,
    long TotalAmount);

public static class OrderPriceCalculator
{
    public static OrderPricingResult Calculate(OrderPricingInput input)
    {
        var lineDrafts = new List<(PricingLineInput Src, long EffUnit, long Gross, long Disc, long Net)>(input.Lines.Count);
        long subtotal = 0;
        long itemDiscountTotal = 0;

        foreach (var line in input.Lines)
        {
            if (line.Quantity <= 0)
                continue;

            var effUnit = line.UnitPrice + line.AddonsUnitTotal;
            var gross = RoundHalfUp(effUnit * line.Quantity);
            var disc = Math.Clamp(line.LineDiscountAmount, 0, gross);
            var net = gross - disc;

            subtotal += net;
            itemDiscountTotal += disc;
            lineDrafts.Add((line, effUnit, gross, disc, net));
        }

        long orderDiscount = input.OrderDiscountType == DiscountType.Percent
            ? RoundHalfUp(subtotal * Math.Clamp(input.OrderDiscountPercent, 0m, 100m) / 100m)
            : Math.Clamp(input.OrderDiscountValue, 0, subtotal);

        var afterDiscount = subtotal - orderDiscount;

        // Distribute orderDiscount proportionally across lines so per-line VAT is exact
        var discountShares = DistributeProportionally(
            orderDiscount,
            lineDrafts.Select(d => (decimal)d.Net).ToList());

        var pricedLines = new List<PricedLineResult>(lineDrafts.Count);
        long linesTaxTotal = 0;

        for (var i = 0; i < lineDrafts.Count; i++)
        {
            var (src, effUnit, gross, disc, net) = lineDrafts[i];
            var discShare = discountShares[i];
            var taxableBase = net - discShare;
            var rate = src.IsTaxable ? (src.TaxRateOverride ?? input.GlobalTaxRate) : 0m;

            long lineTax = 0;
            if (input.TaxEnabled && src.IsTaxable && rate > 0 && taxableBase > 0)
            {
                lineTax = input.TaxMode == TaxMode.Exclusive
                    ? RoundHalfUp(taxableBase * rate / 100m)
                    : RoundHalfUp(taxableBase * rate / (100m + rate));
            }

            linesTaxTotal += lineTax;
            pricedLines.Add(new PricedLineResult(
                src.LineId,
                src.Name,
                src.Quantity,
                effUnit,
                gross,
                disc,
                net,
                discShare,
                taxableBase,
                src.IsTaxable,
                rate,
                lineTax));
        }

        var serviceCharge = input.ServiceChargeRate > 0 && afterDiscount > 0
            ? RoundHalfUp(afterDiscount * input.ServiceChargeRate / 100m)
            : 0;

        long serviceTax = 0;
        if (input.TaxEnabled && input.TaxOnServiceCharge && serviceCharge > 0 && input.GlobalTaxRate > 0)
        {
            serviceTax = input.TaxMode == TaxMode.Exclusive
                ? RoundHalfUp(serviceCharge * input.GlobalTaxRate / 100m)
                : RoundHalfUp(serviceCharge * input.GlobalTaxRate / (100m + input.GlobalTaxRate));
        }

        var totalTax = linesTaxTotal + serviceTax;
        var preTipTotal = input.TaxMode == TaxMode.Exclusive
            ? afterDiscount + serviceCharge + totalTax
            : afterDiscount + serviceCharge;

        var delivery = Math.Max(0, input.DeliveryFee);
        var tip = Math.Max(0, input.TipAmount);
        var rawTotal = preTipTotal + delivery + tip;
        var finalTotal = ApplyRounding(rawTotal, input.RoundingMode);
        var roundingAdjustment = finalTotal - rawTotal;

        return new OrderPricingResult(
            pricedLines,
            subtotal,
            itemDiscountTotal,
            orderDiscount,
            afterDiscount,
            serviceCharge,
            totalTax,
            delivery,
            tip,
            roundingAdjustment,
            finalTotal);
    }

    public static long RoundHalfUp(decimal value) =>
        (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    public static long ApplyRounding(long amount, RoundingMode mode)
    {
        if (mode == RoundingMode.None || amount <= 0)
            return amount;

        var step = (long)mode;
        return RoundHalfUp((decimal)amount / step) * step;
    }

    /// <summary>
    /// Largest-Remainder (Hamilton) integer distribution.
    /// Guarantees sum(result) == totalAmount with 0 Rial drift for any positive or negative totalAmount.
    /// </summary>
    public static long[] DistributeProportionally(long totalAmount, IReadOnlyList<decimal> weights)
    {
        var count = weights.Count;
        var result = new long[count];
        if (count == 0 || totalAmount == 0)
            return result;

        var totalWeight = weights.Sum();
        if (totalWeight <= 0)
        {
            result[0] = totalAmount;
            return result;
        }

        var sign = Math.Sign(totalAmount);
        var absTotal = Math.Abs(totalAmount);

        var floors = new long[count];
        var remainders = new (int Index, decimal Remainder)[count];
        long floorSum = 0;

        for (var i = 0; i < count; i++)
        {
            var exact = absTotal * (weights[i] / totalWeight);
            var floored = (long)Math.Floor(exact);
            floors[i] = floored;
            floorSum += floored;
            remainders[i] = (i, exact - floored);
        }

        var leftover = absTotal - floorSum;
        Array.Sort(remainders, (a, b) =>
        {
            var cmp = b.Remainder.CompareTo(a.Remainder);
            return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
        });

        for (var i = 0; i < leftover; i++)
        {
            floors[remainders[i].Index]++;
        }

        for (var i = 0; i < count; i++)
        {
            result[i] = floors[i] * sign;
        }

        return result;
    }
}

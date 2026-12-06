using Aria.Domain.Exceptions;

namespace Aria.Domain.Pricing;

public enum SplitMode
{
    ByItemAndShared = 1,
    Equal = 2,
    CustomAmount = 3
}

public sealed record SplitGroupItemAssignmentInput(long OrderItemId, decimal Quantity);

public sealed record SplitSharedItemInput(
    long OrderItemId,
    decimal Quantity,
    IReadOnlyList<int>? ParticipantGroupIndices = null); // null/empty = all groups

public sealed record SplitGroupDefinitionInput(
    string Label,
    IReadOnlyList<SplitGroupItemAssignmentInput>? Assignments = null,
    long? CustomAmount = null);

public sealed record SplitBillRequestInput(
    SplitMode Mode,
    OrderPricingResult OrderPricing,
    IReadOnlyList<SplitGroupDefinitionInput> Groups,
    IReadOnlyList<SplitSharedItemInput>? SharedItems = null);

public sealed record SplitGroupLineItemResult(
    long OrderItemId,
    string DisplayName,
    decimal AssignedQuantity,
    bool IsShared,
    int ShareDenominator,
    long Amount);

public sealed record SplitGroupResult(
    int GroupIndex,
    string Label,
    long Subtotal,
    long DiscountShare,
    long ServiceChargeShare,
    long TaxShare,
    long DeliveryShare,
    long TipShare,
    long RoundingShare,
    long FinalTotal,
    IReadOnlyList<SplitGroupLineItemResult> Items);

public sealed record SplitBillResult(
    SplitMode Mode,
    long OrderTotalAmount,
    IReadOnlyList<SplitGroupResult> Groups);

public static class SplitBillCalculator
{
    public static SplitBillResult Calculate(SplitBillRequestInput input)
    {
        if (input.Groups.Count < 2)
            throw new AriaDomainException("SPLIT_MIN_GROUPS", "برای فروش دونگی حداقل ۲ نفر لازم است.", 400);

        return input.Mode switch
        {
            SplitMode.Equal => CalculateEqual(input),
            SplitMode.CustomAmount => CalculateCustom(input),
            SplitMode.ByItemAndShared => CalculateByItemAndShared(input),
            _ => throw new AriaDomainException("INVALID_SPLIT_MODE", "روش تقسیم فاکتور نامعتبر است.", 400)
        };
    }

    private static SplitBillResult CalculateEqual(SplitBillRequestInput input)
    {
        var n = input.Groups.Count;
        var weights = Enumerable.Repeat(1m, n).ToList();
        var exactTotals = OrderPriceCalculator.DistributeProportionally(input.OrderPricing.TotalAmount, weights);
        var baseResult = BuildProportionalResult(
            SplitMode.Equal,
            input.OrderPricing,
            input.Groups.Select(g => g.Label).ToList(),
            weights,
            null);

        var adjusted = new List<SplitGroupResult>(n);
        for (var i = 0; i < n; i++)
        {
            var g = baseResult.Groups[i];
            var diff = exactTotals[i] - g.FinalTotal;
            adjusted.Add(g with { RoundingShare = g.RoundingShare + diff, FinalTotal = exactTotals[i] });
        }

        return new SplitBillResult(SplitMode.Equal, input.OrderPricing.TotalAmount, adjusted);
    }

    private static SplitBillResult CalculateCustom(SplitBillRequestInput input)
    {
        var amounts = input.Groups.Select(g => g.CustomAmount ?? 0L).ToList();
        if (amounts.Any(a => a <= 0))
            throw new AriaDomainException("SPLIT_EMPTY_GROUP", "مبلغ سهم هر نفر باید بزرگ‌تر از صفر باشد.", 400);

        var sum = amounts.Sum();
        if (sum != input.OrderPricing.TotalAmount)
        {
            throw new AriaDomainException(
                "SPLIT_AMOUNT_MISMATCH",
                $"جمع مبالغ تقسیم‌شده ({sum}) با مبلغ کل فاکتور ({input.OrderPricing.TotalAmount}) برابر نیست.",
                400);
        }

        var weights = amounts.Select(a => (decimal)a).ToList();
        var baseResult = BuildProportionalResult(SplitMode.CustomAmount, input.OrderPricing, input.Groups.Select(g => g.Label).ToList(), weights, null);
        // Ensure exact requested CustomAmount per group by absorbing any 1-Rial rounding into RoundingShare
        var adjusted = new List<SplitGroupResult>(baseResult.Groups.Count);
        for (var i = 0; i < baseResult.Groups.Count; i++)
        {
            var g = baseResult.Groups[i];
            var diff = amounts[i] - g.FinalTotal;
            adjusted.Add(g with { RoundingShare = g.RoundingShare + diff, FinalTotal = amounts[i] });
        }

        return new SplitBillResult(SplitMode.CustomAmount, input.OrderPricing.TotalAmount, adjusted);
    }

    private static SplitBillResult CalculateByItemAndShared(SplitBillRequestInput input)
    {
        var lineMap = input.OrderPricing.Lines.ToDictionary(l => l.LineId);
        var remaining = input.OrderPricing.Lines.ToDictionary(l => l.LineId, l => l.Quantity);
        var n = input.Groups.Count;

        var groupItems = Enumerable.Range(0, n).Select(_ => new List<SplitGroupLineItemResult>()).ToArray();
        var groupSubtotals = new long[n];

        // Track remaining Rial budget per line so unit-price rounding never creates drift
        var lineBudgetRemaining = input.OrderPricing.Lines.ToDictionary(l => l.LineId, l => l.LineNet);

        // 1. Direct per-group assignments
        for (var gi = 0; gi < n; gi++)
        {
            var assignments = input.Groups[gi].Assignments ?? [];
            foreach (var a in assignments)
            {
                if (a.Quantity <= 0)
                    continue;

                if (!lineMap.TryGetValue(a.OrderItemId, out var line))
                    throw new AriaDomainException("SPLIT_ITEM_NOT_FOUND", $"آیتم شماره {a.OrderItemId} در سفارش یافت نشد.", 400);

                if (remaining[a.OrderItemId] < a.Quantity)
                    throw new AriaDomainException("SPLIT_QTY_EXCEEDED", $"تعداد تخصیص‌داده‌شده برای «{line.Name}» از تعداد سفارش بیشتر است.", 400);

                remaining[a.OrderItemId] -= a.Quantity;
                long amount;
                if (remaining[a.OrderItemId] == 0)
                {
                    amount = lineBudgetRemaining[a.OrderItemId];
                }
                else
                {
                    amount = OrderPriceCalculator.RoundHalfUp(line.LineNet * (a.Quantity / line.Quantity));
                }

                lineBudgetRemaining[a.OrderItemId] -= amount;
                groupSubtotals[gi] += amount;
                groupItems[gi].Add(new SplitGroupLineItemResult(a.OrderItemId, line.Name, a.Quantity, false, 1, amount));
            }
        }

        // 2. Shared items (across all groups or selected subset)
        foreach (var shared in input.SharedItems ?? [])
        {
            if (shared.Quantity <= 0)
                continue;

            if (!lineMap.TryGetValue(shared.OrderItemId, out var line))
                throw new AriaDomainException("SPLIT_ITEM_NOT_FOUND", $"آیتم شماره {shared.OrderItemId} در سفارش یافت نشد.", 400);

            if (remaining[shared.OrderItemId] < shared.Quantity)
                throw new AriaDomainException("SPLIT_QTY_EXCEEDED", $"تعداد مشترک برای «{line.Name}» از باقیمانده سفارش بیشتر است.", 400);

            var participants = (shared.ParticipantGroupIndices is { Count: > 0 }
                ? shared.ParticipantGroupIndices.Distinct().ToList()
                : Enumerable.Range(0, n).ToList());

            if (participants.Any(idx => idx < 0 || idx >= n))
                throw new AriaDomainException("SPLIT_INVALID_PARTICIPANT", "اندیس نفر مشترک نامعتبر است.", 400);

            remaining[shared.OrderItemId] -= shared.Quantity;
            long sharedTotalAmount = remaining[shared.OrderItemId] == 0
                ? lineBudgetRemaining[shared.OrderItemId]
                : OrderPriceCalculator.RoundHalfUp(line.LineNet * (shared.Quantity / line.Quantity));
            lineBudgetRemaining[shared.OrderItemId] -= sharedTotalAmount;

            var equalWeights = Enumerable.Repeat(1m, participants.Count).ToList();
            var shares = OrderPriceCalculator.DistributeProportionally(sharedTotalAmount, equalWeights);

            for (var pi = 0; pi < participants.Count; pi++)
            {
                var gi = participants[pi];
                groupSubtotals[gi] += shares[pi];
                groupItems[gi].Add(new SplitGroupLineItemResult(
                    shared.OrderItemId,
                    $"{line.Name} (مشترک)",
                    shared.Quantity,
                    true,
                    participants.Count,
                    shares[pi]));
            }
        }

        // 3. Validate all items assigned & no empty group
        if (remaining.Values.Any(q => q > 0))
            throw new AriaDomainException("SPLIT_UNASSIGNED_ITEMS", "برخی اقلام سفارش هنوز تخصیص داده نشده‌اند.", 400);

        if (groupSubtotals.Any(t => t <= 0))
            throw new AriaDomainException("SPLIT_EMPTY_GROUP", "گروه‌هایی بدون آیتم وجود دارد.", 400);

        var weights = groupSubtotals.Select(t => (decimal)t).ToList();
        return BuildProportionalResult(
            SplitMode.ByItemAndShared,
            input.OrderPricing,
            input.Groups.Select(g => g.Label).ToList(),
            weights,
            (groupSubtotals, groupItems));
    }

    private static SplitBillResult BuildProportionalResult(
        SplitMode mode,
        OrderPricingResult pricing,
        IReadOnlyList<string> labels,
        IReadOnlyList<decimal> weights,
        (long[] Subtotals, List<SplitGroupLineItemResult>[] Items)? itemSplit)
    {
        var n = labels.Count;
        var subtotals = itemSplit?.Subtotals ?? OrderPriceCalculator.DistributeProportionally(pricing.Subtotal, weights);
        var discounts = OrderPriceCalculator.DistributeProportionally(pricing.OrderDiscountAmount, weights);
        var services = OrderPriceCalculator.DistributeProportionally(pricing.ServiceChargeAmount, weights);
        var taxes = OrderPriceCalculator.DistributeProportionally(pricing.TaxAmount, weights);
        var deliveries = OrderPriceCalculator.DistributeProportionally(pricing.DeliveryFee, weights);
        var tips = OrderPriceCalculator.DistributeProportionally(pricing.TipAmount, weights);
        var roundings = OrderPriceCalculator.DistributeProportionally(pricing.RoundingAdjustment, weights);

        // Compute each group's final total from distributed components
        var isExclusive = pricing.TotalAmount ==
                          (pricing.Subtotal - pricing.OrderDiscountAmount + pricing.ServiceChargeAmount +
                           pricing.TaxAmount + pricing.DeliveryFee + pricing.TipAmount + pricing.RoundingAdjustment);

        var groups = new List<SplitGroupResult>(n);
        long runningTotal = 0;

        for (var i = 0; i < n; i++)
        {
            var taxContribution = isExclusive ? taxes[i] : 0L;
            var finalTotal = subtotals[i] - discounts[i] + services[i] + taxContribution + deliveries[i] + tips[i] + roundings[i];
            runningTotal += finalTotal;
            groups.Add(new SplitGroupResult(
                i,
                labels[i],
                subtotals[i],
                discounts[i],
                services[i],
                taxes[i],
                deliveries[i],
                tips[i],
                roundings[i],
                finalTotal,
                itemSplit?.Items[i] ?? []));
        }

        // Safety invariant: guarantee 0 Rial drift vs pricing.TotalAmount
        var drift = pricing.TotalAmount - runningTotal;
        if (drift != 0 && groups.Count > 0)
        {
            var last = groups[^1];
            groups[^1] = last with { RoundingShare = last.RoundingShare + drift, FinalTotal = last.FinalTotal + drift };
        }

        return new SplitBillResult(mode, pricing.TotalAmount, groups);
    }
}

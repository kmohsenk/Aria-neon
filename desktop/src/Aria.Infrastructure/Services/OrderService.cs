using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.Auth;
using Aria.Contracts.Pos;
using Aria.Contracts.Security;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Pricing;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class OrderService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuthService authService,
    ISettingsService settingsService,
    IAuditLogger auditLogger,
    IInventoryService inventoryService,
    ILicenseGuard licenseGuard) : IOrderService
{
    public async Task<IReadOnlyList<OrderDto>> GetActiveOrdersAsync(CancellationToken ct = default)
    {
        var orders = await QueryFullOrders()
            .Where(o => o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(ct);

        return orders.Select(MapOrder).ToList();
    }

    public async Task<OrderDto> GetOrderAsync(long orderId, CancellationToken ct = default)
    {
        var order = await QueryFullOrders().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);
        return MapOrder(order);
    }

    public async Task<OrderDto> CreateOrderAsync(CreateOrderRequest req, long actorId, CancellationToken ct = default)
    {
        var shift = await db.CashShifts.FirstOrDefaultAsync(s => s.Status == ShiftStatus.Open, ct)
            ?? throw new AriaDomainException("NO_OPEN_SHIFT", "برای ثبت سفارش ابتدا باید شیفت صندوق را باز کنید.", 400);

        var orderType = Enum.TryParse<OrderType>(req.OrderType, true, out var ot) ? ot : OrderType.DineIn;
        DiningTable? table = null;
        if (orderType == OrderType.DineIn && req.TableId.HasValue)
        {
            table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == req.TableId.Value, ct)
                ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز انتخاب شده یافت نشد.", 404);
        }

        var cfg = await LoadPricingConfigAsync(ct);
        var businessDate = clock.GetCurrentBusinessDate(cfg.CutoffHour);
        var lastNum = await db.Orders
            .Where(o => o.BusinessDate == businessDate)
            .MaxAsync(o => (int?)o.OrderNumber, ct) ?? 0;

        var order = new Order
        {
            OrderNumber = lastNum + 1,
            BusinessDate = businessDate,
            ShiftId = shift.Id,
            Source = OrderSource.Pos,
            OrderType = orderType,
            Status = OrderStatus.Open,
            TableId = table?.Id,
            CustomerId = req.CustomerId,
            DeliveryAddress = req.DeliveryAddress,
            DeliveryFee = Math.Max(0, req.DeliveryFee),
            ServiceChargeRate = orderType == OrderType.DineIn ? cfg.DefaultServiceChargeRate : 0m,
            TaxEnabled = cfg.TaxEnabledDefault,
            TaxMode = cfg.TaxMode,
            TaxRate = cfg.GlobalTaxRate,
            Note = req.Note,
            CreatedBy = actorId,
            CreatedAt = clock.UtcNow,
            UpdatedAt = clock.UtcNow
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);

        if (table is not null)
        {
            table.Status = TableStatus.Occupied;
            table.ActiveOrderId ??= order.Id;
            table.RowVersion++;
            await db.SaveChangesAsync(ct);
        }

        return await GetOrderAsync(order.Id, ct);
    }

    public async Task<OrderDto> AddItemAsync(long orderId, AddOrderItemRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.Quantity <= 0)
            throw new AriaDomainException("INVALID_QTY", "تعداد باید بزرگ‌تر از صفر باشد.", 400);

        var order = await LoadMutableOrderAsync(orderId, ct);
        var menuItem = await db.MenuItems.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == req.MenuItemId && m.DeletedAt == null && m.IsActive, ct)
            ?? throw new AriaDomainException("MENU_ITEM_NOT_FOUND", "آیتم منو یافت نشد.", 404);

        if (!menuItem.IsAvailable)
            throw new AriaDomainException("ITEM_UNAVAILABLE", $"آیتم «{menuItem.Name}» در حال حاضر ناموجود است.", 400);

        var addons = req.AddonIds is { Count: > 0 }
            ? await db.Addons.AsNoTracking().Where(a => req.AddonIds.Contains(a.Id)).ToListAsync(ct)
            : [];

        var addonsUnitTotal = addons.Sum(a => a.PriceDelta);

        var item = new OrderItem
        {
            OrderId = order.Id,
            MenuItemId = menuItem.Id,
            ItemNameSnapshot = menuItem.Name,
            KitchenStationId = menuItem.KitchenStationId,
            Quantity = req.Quantity,
            UnitPrice = menuItem.BasePrice,
            AddonsUnitTotal = addonsUnitTotal,
            DiscountAmount = Math.Max(0, req.DiscountAmount),
            IsTaxable = menuItem.IsTaxable,
            TaxRate = menuItem.IsTaxable ? (menuItem.TaxRateOverride ?? order.TaxRate) : 0m,
            KitchenStatus = OrderItemKitchenStatus.Pending,
            Note = req.Note,
            Addons = addons.Select(a => new OrderItemAddon
            {
                AddonId = a.Id,
                AddonNameSnapshot = a.Name,
                PriceDelta = a.PriceDelta
            }).ToList()
        };

        order.Items.Add(item);
        await RecalculateOrderAsync(order, ct);
        await db.SaveChangesAsync(ct);

        return MapOrder(order);
    }

    public async Task<OrderDto> UpdateItemAsync(
        long orderId, long itemId, UpdateOrderItemRequest req,
        long actorId, long actorRoleId, CancellationToken ct = default)
    {
        if (req.Quantity <= 0)
            throw new AriaDomainException("INVALID_QTY", "تعداد باید بزرگ‌تر از صفر باشد.", 400);

        var order = await LoadMutableOrderAsync(orderId, ct);
        var item = order.Items.FirstOrDefault(i => i.Id == itemId && i.KitchenStatus != OrderItemKitchenStatus.Voided)
            ?? throw new AriaDomainException("ORDER_ITEM_NOT_FOUND", "ردیف سفارش یافت نشد.", 404);

        long? approvedBy = null;
        if (item.KitchenStatus != OrderItemKitchenStatus.Pending && req.Quantity < item.Quantity)
        {
            approvedBy = await EnsureSensitivePermissionOrManagerPinAsync(
                actorRoleId, Permissions.Pos.VoidSentItem, req.ManagerPin, ct);
        }

        var oldQty = item.Quantity;
        item.Quantity = req.Quantity;
        item.DiscountAmount = Math.Max(0, req.DiscountAmount);
        item.Note = req.Note;

        await RecalculateOrderAsync(order, ct);
        await db.SaveChangesAsync(ct);

        if (item.KitchenStatus != OrderItemKitchenStatus.Pending && oldQty != req.Quantity)
        {
            await auditLogger.LogAsync("ORDER_ITEM_MODIFIED_AFTER_KITCHEN", "OrderItem", item.Id.ToString(),
                new { quantity = oldQty }, new { quantity = req.Quantity },
                userId: actorId, approvedByUserId: approvedBy, reason: req.Reason, ct: ct);
        }

        return MapOrder(order);
    }

    public async Task<OrderDto> VoidItemAsync(
        long orderId, long itemId, VoidOrderItemRequest req,
        long actorId, long actorRoleId, CancellationToken ct = default)
    {
        var order = await LoadMutableOrderAsync(orderId, ct);
        var item = order.Items.FirstOrDefault(i => i.Id == itemId && i.KitchenStatus != OrderItemKitchenStatus.Voided)
            ?? throw new AriaDomainException("ORDER_ITEM_NOT_FOUND", "ردیف سفارش یافت نشد.", 404);

        long? approvedBy = null;
        if (item.KitchenStatus != OrderItemKitchenStatus.Pending)
        {
            if (string.IsNullOrWhiteSpace(req.Reason))
                throw new AriaDomainException("VOID_REASON_REQUIRED", "ثبت دلیل ابطال آیتم ارسال‌شده به آشپزخانه الزامی است.", 400);

            approvedBy = await EnsureSensitivePermissionOrManagerPinAsync(
                actorRoleId, Permissions.Pos.VoidSentItem, req.ManagerPin, ct);
        }

        item.KitchenStatus = OrderItemKitchenStatus.Voided;
        item.VoidedAt = clock.UtcNow;
        item.VoidedBy = actorId;
        item.VoidReason = req.Reason;

        await RecalculateOrderAsync(order, ct);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("ORDER_ITEM_VOIDED", "OrderItem", item.Id.ToString(),
            new { item.ItemNameSnapshot, item.Quantity, item.LineTotal }, null,
            userId: actorId, approvedByUserId: approvedBy, reason: req.Reason, ct: ct);

        return MapOrder(order);
    }

    public async Task<SendToKitchenResponse> SendToKitchenAsync(long orderId, long actorId, CancellationToken ct = default)
    {
        var order = await LoadMutableOrderAsync(orderId, ct);
        var hadPreviouslySent = order.Items.Any(i => i.KitchenStatus is OrderItemKitchenStatus.Sent or OrderItemKitchenStatus.Preparing or OrderItemKitchenStatus.Ready or OrderItemKitchenStatus.Served);

        // DELTA PRINT: strictly select ONLY Pending items (never re-print already sent items!)
        var pendingItems = order.Items.Where(i => i.KitchenStatus == OrderItemKitchenStatus.Pending).ToList();
        if (pendingItems.Count == 0)
            return new SendToKitchenResponse(order.Id, order.OrderNumber, hadPreviouslySent, []);

        var menuItemIds = pendingItems.Select(i => i.MenuItemId).Distinct().ToList();
        var comboLookup = await db.MenuItemCombos.AsNoTracking()
            .Include(c => c.ComponentMenuItem)
            .Where(c => menuItemIds.Contains(c.ComboMenuItemId))
            .ToListAsync(ct);
        var combosByParent = comboLookup.GroupBy(c => c.ComboMenuItemId).ToDictionary(g => g.Key, g => g.ToList());

        var dispatched = new List<KitchenDispatchedItemDto>();
        var now = clock.UtcNow;

        foreach (var item in pendingItems)
        {
            item.KitchenStatus = OrderItemKitchenStatus.Sent;
            item.SentToKitchenAt = now;

            var addonNames = item.Addons.Select(a => a.AddonNameSnapshot).ToList();
            if (combosByParent.TryGetValue(item.MenuItemId, out var components) && components.Count > 0)
            {
                // Expand combo into individual station components for kitchen routing
                foreach (var comp in components)
                {
                    dispatched.Add(new KitchenDispatchedItemDto(
                        item.Id,
                        comp.ComponentMenuItem.KitchenStationId,
                        $"{comp.ComponentMenuItem.Name} (پک {item.ItemNameSnapshot})",
                        item.Quantity * comp.Quantity,
                        item.Note,
                        addonNames));
                }
            }
            else
            {
                dispatched.Add(new KitchenDispatchedItemDto(
                    item.Id,
                    item.KitchenStationId,
                    item.ItemNameSnapshot,
                    item.Quantity,
                    item.Note,
                    addonNames));
            }
        }

        if (order.Status == OrderStatus.Open)
            order.Status = OrderStatus.InKitchen;
        order.UpdatedAt = now;
        order.RowVersion++;
        await db.SaveChangesAsync(ct);

        return new SendToKitchenResponse(order.Id, order.OrderNumber, hadPreviouslySent, dispatched);
    }

    public async Task<OrderDto> CancelOrderAsync(
        long orderId, CancelOrderRequest req,
        long actorId, long actorRoleId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Reason))
            throw new AriaDomainException("CANCEL_REASON_REQUIRED", "ثبت دلیل لغو سفارش الزامی است.", 400);

        var order = await LoadMutableOrderAsync(orderId, ct);
        if (order.PaidAmount > 0)
            throw new AriaDomainException("ORDER_HAS_PAYMENTS", "سفارش دارای پرداخت ثبت‌شده است و قابل لغو نیست.", 400);

        var approvedBy = await EnsureSensitivePermissionOrManagerPinAsync(
            actorRoleId, Permissions.Pos.CancelOrder, req.ManagerPin, ct);

        order.Status = OrderStatus.Cancelled;
        order.CancelledAt = clock.UtcNow;
        order.CancelReason = req.Reason;
        order.RowVersion++;

        await db.SaveChangesAsync(ct);
        await FreeTableIfNoOpenOrdersAsync(order.TableId, ct);

        await auditLogger.LogAsync("ORDER_CANCELLED", "Order", order.Id.ToString(),
            new { order.OrderNumber, order.TotalAmount }, null,
            userId: actorId, approvedByUserId: approvedBy, reason: req.Reason, ct: ct);

        return MapOrder(order);
    }

    public async Task<OrderDto> PreviewTotalsAsync(long orderId, OrderTotalsAdjustmentRequest req, CancellationToken ct = default)
    {
        var order = await QueryFullOrders().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        var cfg = await LoadPricingConfigAsync(ct);
        ApplyAdjustmentsToOrderModel(order, req);
        var pricing = ComputeOrderPricing(order, cfg);
        ApplyPricingResultToOrder(order, pricing);
        return MapOrder(order);
    }

    public async Task<OrderDto> ApplySplitAsync(long orderId, SplitOrderRequest req, long actorId, CancellationToken ct = default)
    {
        var order = await LoadMutableOrderAsync(orderId, ct);
        if (order.SplitGroups.Any(g => g.Status == SplitGroupStatus.Paid))
            throw new AriaDomainException("SPLIT_ALREADY_PARTIALLY_PAID", "بخشی از تقسیم دونگی پرداخت شده است و امکان تغییر تقسیم وجود ندارد.", 400);

        var mode = Enum.TryParse<SplitMode>(req.Mode, true, out var m) ? m : SplitMode.ByItemAndShared;
        var cfg = await LoadPricingConfigAsync(ct);
        var pricing = ComputeOrderPricing(order, cfg);
        ApplyPricingResultToOrder(order, pricing);

        var splitResult = SplitBillCalculator.Calculate(new SplitBillRequestInput(
            mode,
            pricing,
            req.Groups.Select(g => new SplitGroupDefinitionInput(
                g.Label,
                g.Assignments?.Select(a => new SplitGroupItemAssignmentInput(a.OrderItemId, a.Quantity)).ToList(),
                g.CustomAmount)).ToList(),
            req.SharedItems?.Select(s => new SplitSharedItemInput(s.OrderItemId, s.Quantity, s.ParticipantGroupIndices)).ToList()));

        db.OrderSplitGroups.RemoveRange(order.SplitGroups);
        order.SplitGroups.Clear();

        foreach (var g in splitResult.Groups)
        {
            order.SplitGroups.Add(new OrderSplitGroup
            {
                OrderId = order.Id,
                GroupIndex = g.GroupIndex,
                Label = g.Label,
                Subtotal = g.Subtotal,
                DiscountShare = g.DiscountShare,
                ServiceChargeShare = g.ServiceChargeShare,
                TaxShare = g.TaxShare,
                TipShare = g.TipShare,
                RoundingShare = g.RoundingShare,
                FinalTotal = g.FinalTotal,
                PaidAmount = 0,
                Status = SplitGroupStatus.Unpaid,
                Assignments = g.Items.Select(i => new OrderSplitAssignment
                {
                    OrderItemId = i.OrderItemId,
                    DisplayName = i.DisplayName,
                    AssignedQuantity = i.AssignedQuantity,
                    IsShared = i.IsShared,
                    ShareDenominator = i.ShareDenominator,
                    Amount = i.Amount
                }).ToList()
            });
        }

        order.IsSplit = true;
        order.SplitMode = mode;
        order.RowVersion++;
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("ORDER_SPLIT_APPLIED", "Order", order.Id.ToString(),
            after: new { mode = mode.ToString(), groupCount = splitResult.Groups.Count, order.TotalAmount },
            userId: actorId, ct: ct);

        return MapOrder(order);
    }

    public async Task<OrderDto> ClearSplitAsync(long orderId, long actorId, CancellationToken ct = default)
    {
        var order = await LoadMutableOrderAsync(orderId, ct);
        if (order.SplitGroups.Any(g => g.Status == SplitGroupStatus.Paid))
            throw new AriaDomainException("SPLIT_ALREADY_PARTIALLY_PAID", "بخشی از تقسیم دونگی پرداخت شده و قابل پاک کردن نیست.", 400);

        db.OrderSplitGroups.RemoveRange(order.SplitGroups);
        order.SplitGroups.Clear();
        order.IsSplit = false;
        order.SplitMode = null;
        order.RowVersion++;
        await db.SaveChangesAsync(ct);
        return MapOrder(order);
    }

    public async Task<IReadOnlyList<OrderDto>> SettleAsync(
        SettleOrderRequest req, long actorId, long actorRoleId, CancellationToken ct = default)
    {
        if (req.OrderIds is null || req.OrderIds.Count == 0)
            throw new AriaDomainException("NO_ORDERS", "هیچ سفارشی برای تسویه انتخاب نشده است.", 400);
        if (req.Payments is null || req.Payments.Count == 0)
            throw new AriaDomainException("NO_PAYMENTS", "حداقل یک روش پرداخت وارد کنید.", 400);

        var shift = await db.CashShifts.FirstOrDefaultAsync(s => s.Status == ShiftStatus.Open, ct)
            ?? throw new AriaDomainException("NO_OPEN_SHIFT", "برای تسویه حساب ابتدا شیفت صندوق را باز کنید.", 400);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var orders = await QueryFullOrders()
            .Where(o => req.OrderIds.Contains(o.Id))
            .ToListAsync(ct);

        if (orders.Count != req.OrderIds.Distinct().Count())
            throw new AriaDomainException("ORDER_NOT_FOUND", "یک یا چند سفارش یافت نشد.", 404);

        if (orders.Any(o => o.Status is OrderStatus.Settled or OrderStatus.Cancelled))
            throw new AriaDomainException("ORDER_ALREADY_CLOSED", "یکی از سفارش‌ها قبلاً تسویه یا لغو شده است.", 400);

        // Progressive Split Bill (Dongi) Settlement for a single split group
        if (req.SplitGroupId.HasValue)
        {
            if (orders.Count != 1)
                throw new AriaDomainException("SPLIT_SINGLE_ORDER", "تسویه دونگی مرحله‌ای فقط برای یک سفارش مجاز است.", 400);

            var order = orders[0];
            var group = order.SplitGroups.FirstOrDefault(g => g.Id == req.SplitGroupId.Value)
                ?? throw new AriaDomainException("SPLIT_GROUP_NOT_FOUND", "گروه دونگی یافت نشد.", 404);

            if (group.Status == SplitGroupStatus.Paid)
                throw new AriaDomainException("SPLIT_GROUP_ALREADY_PAID", "سهم این نفر قبلاً تسویه شده است.", 400);

            var paymentSum = req.Payments.Sum(p => p.Amount);
            if (paymentSum != group.FinalTotal)
                throw new AriaDomainException("PAYMENT_MISMATCH", $"جمع پرداخت‌ها ({paymentSum}) با سهم {group.Label} ({group.FinalTotal}) برابر نیست.", 400);

            foreach (var p in req.Payments)
            {
                order.Payments.Add(CreatePaymentEntity(order.Id, group.Id, shift.Id, p, actorId));
            }

            group.PaidAmount = paymentSum;
            group.Status = SplitGroupStatus.Paid;
            order.PaidAmount += paymentSum;
            order.UpdatedAt = clock.UtcNow;
            order.RowVersion++;

            // Only transition order to SETTLED & free table when ALL split groups are PAID
            if (order.SplitGroups.All(g => g.Status == SplitGroupStatus.Paid))
            {
                await FinalizeSettledOrderAsync(order, actorId, ct);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (order.Status == OrderStatus.Settled)
                await FreeTableIfNoOpenOrdersAsync(order.TableId, ct);

            return [MapOrder(order)];
        }

        // Standard single or multi-order settlement
        var cfg = await LoadPricingConfigAsync(ct);
        long? taxToggleApprovedBy = null;
        if (req.Adjustments is not null)
        {
            if (!req.Adjustments.TaxEnabled)
            {
                taxToggleApprovedBy = await EnsureSensitivePermissionOrManagerPinAsync(
                    actorRoleId, Permissions.Pos.ToggleTax, req.Adjustments.ManagerPin, ct);
            }

            // Apply adjustments proportionally or to primary order
            ApplyAdjustmentsToOrderModel(orders[0], req.Adjustments);
            foreach (var o in orders)
            {
                o.TaxEnabled = req.Adjustments.TaxEnabled;
                if (req.CustomerId.HasValue) o.CustomerId = req.CustomerId;
                var pricing = ComputeOrderPricing(o, cfg);
                ApplyPricingResultToOrder(o, pricing);
            }
        }
        else if (req.CustomerId.HasValue)
        {
            foreach (var o in orders) o.CustomerId = req.CustomerId;
        }

        var grandTotal = orders.Sum(o => o.TotalAmount - o.PaidAmount);
        var totalPaid = req.Payments.Sum(p => p.Amount);
        if (totalPaid != grandTotal)
            throw new AriaDomainException("PAYMENT_MISMATCH", $"جمع پرداخت‌ها ({totalPaid}) با مبلغ قابل پرداخت ({grandTotal}) برابر نیست.", 400);

        // Attach payments to first order (or distribute if multi-order)
        var primaryOrder = orders[0];
        foreach (var p in req.Payments)
        {
            primaryOrder.Payments.Add(CreatePaymentEntity(primaryOrder.Id, null, shift.Id, p, actorId));
        }

        foreach (var o in orders)
        {
            o.PaidAmount = o.TotalAmount;
            await FinalizeSettledOrderAsync(o, actorId, ct);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        foreach (var tableId in orders.Select(o => o.TableId).Where(id => id.HasValue).Distinct())
        {
            await FreeTableIfNoOpenOrdersAsync(tableId, ct);
        }

        if (req.Adjustments is { TaxEnabled: false })
        {
            await auditLogger.LogAsync("ORDER_TAX_DISABLED", "Order", primaryOrder.Id.ToString(),
                after: new { orderIds = req.OrderIds, taxEnabled = false },
                userId: actorId, approvedByUserId: taxToggleApprovedBy, ct: ct);
        }

        await auditLogger.LogAsync("ORDER_SETTLED", "Order", primaryOrder.Id.ToString(),
            after: new { orderIds = req.OrderIds, grandTotal, paymentCount = req.Payments.Count },
            userId: actorId, ct: ct);

        return orders.Select(MapOrder).ToList();
    }

    private async Task FinalizeSettledOrderAsync(Order order, long actorId, CancellationToken ct)
    {
        order.Status = OrderStatus.Settled;
        order.SettledBy = actorId;
        order.SettledAt = clock.UtcNow;
        order.UpdatedAt = clock.UtcNow;
        order.InvoiceNumber ??= await GenerateNextInvoiceNumberAsync(order.BusinessDate, ct);
        order.RowVersion++;

        // 1. Auto-post completed payments to operational accounting ledger & bank balances
        foreach (var p in order.Payments.Where(x => x.Status == PaymentStatus.Completed))
        {
            if (p.Method == PaymentMethod.Credit && order.CustomerId.HasValue)
            {
                var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == order.CustomerId.Value, ct);
                if (customer is not null)
                {
                    if (customer.CreditLimit > 0 && customer.CreditBalance + p.Amount > customer.CreditLimit)
                        throw new AriaDomainException("INSUFFICIENT_CREDIT_LIMIT", "مبلغ پرداخت اعتباری از سقف اعتبار مشتری بیشتر است.", 400);
                    customer.CreditBalance += p.Amount;
                }
                continue;
            }

            if (p.Method is PaymentMethod.Cash or PaymentMethod.PosCard or PaymentMethod.CardTransfer or PaymentMethod.Online)
            {
                var isBank = p.Method != PaymentMethod.Cash;
                db.CashBankTransactions.Add(new CashBankTransaction
                {
                    TransactionDate = p.PaidAt,
                    BusinessDate = order.BusinessDate,
                    AccountType = isBank ? LedgerAccountType.Bank : LedgerAccountType.CashRegister,
                    BankAccountId = p.BankAccountId,
                    Direction = LedgerDirection.In,
                    Category = "SALE",
                    Amount = p.Amount,
                    ReferenceType = "Order",
                    ReferenceId = order.Id,
                    Description = $"فروش سفارش #{order.OrderNumber}",
                    CreatedBy = actorId
                });

                if (isBank && p.BankAccountId.HasValue)
                {
                    var bank = await db.BankAccounts.FirstOrDefaultAsync(b => b.Id == p.BankAccountId.Value, ct);
                    if (bank is not null) bank.CurrentBalance += p.Amount;
                }
            }
        }

        // 2. Auto-award loyalty points when Loyalty module is licensed (1 point per 100,000 Rial)
        if (order.CustomerId.HasValue && await licenseGuard.IsModuleEnabledAsync(Aria.Licensing.LicenseFeature.Loyalty, ct))
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == order.CustomerId.Value, ct);
            var earned = (int)(order.TotalAmount / 100_000);
            if (customer is not null && earned > 0)
            {
                customer.PointsBalance += earned;
                customer.LoyaltyTier = customer.PointsBalance switch
                {
                    >= 5000 => LoyaltyTier.Platinum,
                    >= 2000 => LoyaltyTier.Gold,
                    >= 500 => LoyaltyTier.Silver,
                    _ => LoyaltyTier.Bronze
                };
                db.LoyaltyTransactions.Add(new LoyaltyTransaction
                {
                    CustomerId = customer.Id,
                    OrderId = order.Id,
                    Type = LoyaltyTxType.Earn,
                    PointsDelta = earned,
                    BalanceAfter = customer.PointsBalance,
                    Note = $"امتیاز خرید سفارش #{order.OrderNumber}",
                    CreatedAt = clock.UtcNow
                });
            }
        }

        // 3. Auto-deduct recipe stock when Inventory module is licensed
        await inventoryService.DeductStockForOrderAsync(order.Id, actorId, ct);
    }

    private async Task<string> GenerateNextInvoiceNumberAsync(DateOnly businessDate, CancellationToken ct)
    {
        var prefix = JalaliDateConverter.FormatJalaliDate(businessDate, persianDigits: false).Replace("/", "");
        var countToday = await db.Orders.CountAsync(o => o.InvoiceNumber != null && o.InvoiceNumber.StartsWith(prefix), ct);
        return $"{prefix}-{(countToday + 1):0000}";
    }

    private async Task FreeTableIfNoOpenOrdersAsync(long? tableId, CancellationToken ct)
    {
        if (!tableId.HasValue) return;
        var hasOtherOpen = await db.Orders.AnyAsync(
            o => o.TableId == tableId.Value && o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled, ct);
        if (hasOtherOpen) return;

        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId.Value, ct);
        if (table is null) return;
        table.Status = TableStatus.Free;
        table.ActiveOrderId = null;
        table.BillRequested = false;
        table.RowVersion++;
        await db.SaveChangesAsync(ct);
    }

    private Payment CreatePaymentEntity(long orderId, long? splitGroupId, long shiftId, SettlementPaymentInput p, long actorId)
    {
        if (p.Amount <= 0)
            throw new AriaDomainException("INVALID_PAYMENT_AMOUNT", "مبلغ پرداخت باید بزرگ‌تر از صفر باشد.", 400);

        if (!Enum.TryParse<PaymentMethod>(p.Method, true, out var method))
            throw new AriaDomainException("INVALID_PAYMENT_METHOD", $"روش پرداخت «{p.Method}» نامعتبر است.", 400);

        return new Payment
        {
            OrderId = orderId,
            SplitGroupId = splitGroupId,
            ShiftId = shiftId,
            Method = method,
            Amount = p.Amount,
            BankAccountId = p.BankAccountId,
            PosTerminalId = p.PosTerminalId,
            ReferenceNumber = p.ReferenceNumber,
            TraceNumber = p.TraceNumber,
            Status = PaymentStatus.Completed,
            PaidAt = clock.UtcNow,
            CreatedBy = actorId
        };
    }

    private async Task<long?> EnsureSensitivePermissionOrManagerPinAsync(
        long actorRoleId, string permission, string? managerPin, CancellationToken ct)
    {
        var perms = await authService.GetPermissionsForRoleAsync(actorRoleId, ct);
        if (perms.Contains(permission))
            return null;

        if (string.IsNullOrWhiteSpace(managerPin))
            throw new AriaDomainException("MANAGER_PIN_REQUIRED", "برای این عملیات مجوز کافی ندارید؛ لطفاً پین مدیر را وارد کنید.", 403);

        var verify = await authService.VerifyManagerPinAsync(new VerifyManagerPinRequest(managerPin, permission), ct);
        if (!verify.Approved)
            throw new AriaDomainException("INVALID_MANAGER_PIN", "پین مدیر نامعتبر است یا مجوز این عملیات را ندارد.", 403);

        return verify.ApprovedByUserId;
    }

    private async Task<Order> LoadMutableOrderAsync(long orderId, CancellationToken ct)
    {
        var order = await QueryFullOrders().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        if (order.Status is OrderStatus.Settled or OrderStatus.Cancelled)
            throw new AriaDomainException("ORDER_IMMUTABLE", "سفارش تسویه‌شده یا لغوشده قابل ویرایش نیست.", 400);

        return order;
    }

    private IQueryable<Order> QueryFullOrders() =>
        db.Orders
            .Include(o => o.Items).ThenInclude(i => i.Addons)
            .Include(o => o.SplitGroups).ThenInclude(g => g.Assignments)
            .Include(o => o.Payments);

    private async Task RecalculateOrderAsync(Order order, CancellationToken ct)
    {
        var cfg = await LoadPricingConfigAsync(ct);
        var pricing = ComputeOrderPricing(order, cfg);
        ApplyPricingResultToOrder(order, pricing);
        order.UpdatedAt = clock.UtcNow;
        order.RowVersion++;
    }

    private static void ApplyAdjustmentsToOrderModel(Order order, OrderTotalsAdjustmentRequest adj)
    {
        order.OrderDiscountType = Enum.TryParse<DiscountType>(adj.DiscountType, true, out var dt) ? dt : DiscountType.Fixed;
        order.OrderDiscountAmount = Math.Max(0, adj.DiscountValue);
        order.OrderDiscountPercent = Math.Clamp(adj.DiscountPercent, 0m, 100m);
        order.OrderDiscountReason = adj.DiscountReason;
        order.ServiceChargeRate = Math.Max(0, adj.ServiceChargeRate);
        order.TaxEnabled = adj.TaxEnabled;
        order.TipAmount = Math.Max(0, adj.TipAmount);
    }

    private static OrderPricingResult ComputeOrderPricing(Order order, PricingConfig cfg)
    {
        var activeItems = order.Items.Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided).ToList();
        var input = new OrderPricingInput(
            activeItems.Select(i => new PricingLineInput(
                i.Id, i.ItemNameSnapshot, i.Quantity, i.UnitPrice, i.AddonsUnitTotal,
                i.DiscountAmount, i.IsTaxable, i.IsTaxable ? i.TaxRate : 0m)).ToList(),
            order.OrderDiscountType,
            order.OrderDiscountAmount,
            order.OrderDiscountPercent,
            order.ServiceChargeRate,
            order.TaxEnabled,
            order.TaxMode,
            order.TaxRate,
            cfg.TaxOnServiceCharge,
            order.DeliveryFee,
            order.TipAmount,
            cfg.RoundingMode);

        return OrderPriceCalculator.Calculate(input);
    }

    private static void ApplyPricingResultToOrder(Order order, OrderPricingResult res)
    {
        var lineMap = res.Lines.ToDictionary(l => l.LineId);
        foreach (var item in order.Items)
        {
            if (item.KitchenStatus == OrderItemKitchenStatus.Voided)
            {
                item.TaxAmount = 0;
                item.LineTotal = 0;
                continue;
            }
            if (lineMap.TryGetValue(item.Id, out var priced))
            {
                item.TaxAmount = priced.TaxAmount;
                item.LineTotal = priced.LineNet;
            }
        }

        order.Subtotal = res.Subtotal;
        order.ItemDiscountTotal = res.ItemDiscountTotal;
        order.OrderDiscountAmount = res.OrderDiscountAmount;
        order.ServiceChargeAmount = res.ServiceChargeAmount;
        order.TaxAmount = res.TaxAmount;
        order.RoundingAdjustment = res.RoundingAdjustment;
        order.TotalAmount = res.TotalAmount;
    }

    private sealed record PricingConfig(
        decimal GlobalTaxRate,
        TaxMode TaxMode,
        bool TaxEnabledDefault,
        bool TaxOnServiceCharge,
        decimal DefaultServiceChargeRate,
        RoundingMode RoundingMode,
        int CutoffHour);

    private async Task<PricingConfig> LoadPricingConfigAsync(CancellationToken ct)
    {
        var all = (await settingsService.GetAllAsync(null, ct)).ToDictionary(s => s.Key, s => s.ValueJson);
        static T Parse<T>(Dictionary<string, string> m, string k, T fallback)
        {
            if (!m.TryGetValue(k, out var raw)) return fallback;
            try { return JsonSerializer.Deserialize<T>(raw) ?? fallback; } catch { return fallback; }
        }

        var taxModeStr = Parse(all, "tax_mode", "EXCLUSIVE");
        var roundingStr = Parse(all, "rounding_mode", "NONE");
        return new PricingConfig(
            Parse(all, "tax_rate", 10m),
            Enum.TryParse<TaxMode>(taxModeStr, true, out var tm) ? tm : TaxMode.Exclusive,
            Parse(all, "tax_enabled_default", true),
            Parse(all, "tax_on_service_charge", false),
            Parse(all, "service_charge_rate", 0m),
            Enum.TryParse<RoundingMode>(roundingStr, true, out var rm) ? rm : RoundingMode.None,
            Parse(all, "business_day_cutoff_hour", 5));
    }

    private static OrderDto MapOrder(Order o) =>
        new(
            o.Id, o.OrderNumber, o.InvoiceNumber, o.BusinessDate, o.ShiftId,
            o.Source.ToString(), o.OrderType.ToString(), o.Status.ToString(),
            o.TableId, o.CustomerId, o.WaiterId, o.DeliveryAddress, o.DeliveryFee,
            o.Subtotal, o.ItemDiscountTotal, o.OrderDiscountAmount, o.OrderDiscountType.ToString(), o.OrderDiscountPercent, o.OrderDiscountReason,
            o.ServiceChargeRate, o.ServiceChargeAmount, o.TaxEnabled, o.TaxMode.ToString(), o.TaxRate, o.TaxAmount,
            o.TipAmount, o.RoundingAdjustment, o.TotalAmount, o.PaidAmount,
            o.IsSplit, o.SplitMode?.ToString(), o.Note, o.CreatedAt, o.SettledAt,
            o.Items.OrderBy(i => i.Id).Select(i => new OrderItemDto(
                i.Id, i.MenuItemId, i.ItemNameSnapshot, i.KitchenStationId, i.Quantity,
                i.UnitPrice, i.AddonsUnitTotal, i.DiscountAmount, i.IsTaxable, i.TaxRate,
                i.TaxAmount, i.LineTotal, i.KitchenStatus.ToString(), i.Note,
                i.Addons.Select(a => new OrderItemAddonDto(a.AddonId, a.AddonNameSnapshot, a.PriceDelta)).ToList())).ToList(),
            o.SplitGroups.OrderBy(g => g.GroupIndex).Select(g => new OrderSplitGroupDto(
                g.Id, g.GroupIndex, g.Label, g.Subtotal, g.DiscountShare, g.ServiceChargeShare,
                g.TaxShare, g.TipShare, g.RoundingShare, g.FinalTotal, g.PaidAmount, g.Status.ToString(),
                g.Assignments.Select(a => new OrderSplitAssignmentDto(a.OrderItemId, a.DisplayName, a.AssignedQuantity, a.IsShared, a.ShareDenominator, a.Amount)).ToList())).ToList(),
            o.Payments.OrderBy(p => p.Id).Select(p => new PaymentDto(
                p.Id, p.SplitGroupId, p.Method.ToString(), p.Amount, p.BankAccountId, p.PosTerminalId, p.ReferenceNumber, p.PaidAt)).ToList());
}

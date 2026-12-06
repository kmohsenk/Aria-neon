using Aria.Application.Abstractions;
using Aria.Contracts.Business;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Pricing;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class NoOpTaxInvoiceSubmitter : ITaxInvoiceSubmitter
{
    public Task<string?> SubmitInvoiceAsync(long orderId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task CancelInvoiceAsync(long orderId, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class AccountingService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuditLogger auditLogger) : IAccountingService
{
    public async Task<IReadOnlyList<BankAccountDto>> GetBankAccountsAsync(CancellationToken ct = default) =>
        await db.BankAccounts.AsNoTracking().OrderBy(b => b.Id)
            .Select(b => new BankAccountDto(b.Id, b.Name, b.BankName, b.AccountNumber, b.Sheba, b.CurrentBalance, b.IsActive))
            .ToListAsync(ct);

    public async Task<BankAccountDto> CreateBankAccountAsync(UpsertBankAccountRequest req, long actorId, CancellationToken ct = default)
    {
        var entity = new BankAccount
        {
            Name = req.Name.Trim(),
            BankName = req.BankName.Trim(),
            AccountNumber = req.AccountNumber,
            Sheba = req.Sheba,
            CardNumber = req.CardNumber,
            CurrentBalance = req.OpeningBalance,
            IsActive = true
        };
        db.BankAccounts.Add(entity);
        await db.SaveChangesAsync(ct);

        return new BankAccountDto(entity.Id, entity.Name, entity.BankName, entity.AccountNumber, entity.Sheba, entity.CurrentBalance, entity.IsActive);
    }

    public async Task<ExpenseDto> CreateExpenseAsync(CreateExpenseRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.Amount <= 0)
            throw new AriaDomainException("INVALID_AMOUNT", "مبلغ هزینه باید بزرگ‌تر از صفر باشد.", 400);

        var cat = await db.ExpenseCategories.FirstOrDefaultAsync(c => c.Id == req.CategoryId, ct);
        if (cat is null)
        {
            cat = new ExpenseCategory { Name = "هزینه‌های عمومی", IsActive = true };
            db.ExpenseCategories.Add(cat);
            await db.SaveChangesAsync(ct);
        }

        var expense = new Expense
        {
            CategoryId = cat.Id,
            ExpenseDate = req.ExpenseDate,
            Amount = req.Amount,
            TaxAmount = Math.Max(0, req.TaxAmount),
            PaymentMethod = req.PaymentMethod,
            BankAccountId = req.BankAccountId,
            VendorName = req.VendorName,
            Description = req.Description,
            CreatedBy = actorId,
            CreatedAt = clock.UtcNow
        };
        db.Expenses.Add(expense);

        if (req.BankAccountId.HasValue)
        {
            var bank = await db.BankAccounts.FirstOrDefaultAsync(b => b.Id == req.BankAccountId.Value, ct);
            if (bank is not null) bank.CurrentBalance -= (req.Amount + req.TaxAmount);
        }

        db.CashBankTransactions.Add(new CashBankTransaction
        {
            TransactionDate = clock.UtcNow,
            BusinessDate = req.ExpenseDate,
            AccountType = req.BankAccountId.HasValue ? LedgerAccountType.Bank : LedgerAccountType.CashRegister,
            BankAccountId = req.BankAccountId,
            Direction = LedgerDirection.Out,
            Category = "EXPENSE",
            Amount = req.Amount + req.TaxAmount,
            ReferenceType = "Expense",
            Description = req.Description ?? cat.Name,
            CreatedBy = actorId
        });

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("EXPENSE_CREATED", "Expense", expense.Id.ToString(),
            after: new { expense.Amount, expense.TaxAmount, cat.Name }, userId: actorId, ct: ct);

        return new ExpenseDto(expense.Id, cat.Id, cat.Name, expense.ExpenseDate, expense.Amount, expense.TaxAmount, expense.PaymentMethod, expense.VendorName, expense.Description);
    }

    public async Task<IReadOnlyList<ExpenseDto>> GetExpensesAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var q = db.Expenses.AsNoTracking().Include(e => e.Category).AsQueryable();
        if (from.HasValue) q = q.Where(e => e.ExpenseDate >= from.Value);
        if (to.HasValue) q = q.Where(e => e.ExpenseDate <= to.Value);

        return await q.OrderByDescending(e => e.ExpenseDate)
            .Select(e => new ExpenseDto(e.Id, e.CategoryId, e.Category.Name, e.ExpenseDate, e.Amount, e.TaxAmount, e.PaymentMethod, e.VendorName, e.Description))
            .ToListAsync(ct);
    }

    public async Task<ChequeDto> CreateChequeAsync(CreateChequeRequest req, long actorId, CancellationToken ct = default)
    {
        var cheque = new Cheque
        {
            Direction = Enum.TryParse<ChequeDirection>(req.Direction, true, out var d) ? d : ChequeDirection.Payable,
            ChequeNumber = req.ChequeNumber.Trim(),
            SayadId = req.SayadId,
            BankName = req.BankName.Trim(),
            Amount = req.Amount,
            DueDate = req.DueDate,
            CounterpartyName = req.CounterpartyName.Trim(),
            BankAccountId = req.BankAccountId,
            Status = ChequeStatus.Pending,
            CreatedAt = clock.UtcNow
        };
        db.Cheques.Add(cheque);
        await db.SaveChangesAsync(ct);

        return new ChequeDto(cheque.Id, cheque.Direction.ToString(), cheque.ChequeNumber, cheque.SayadId, cheque.BankName, cheque.Amount, cheque.DueDate, cheque.CounterpartyName, cheque.Status.ToString());
    }

    public async Task<ChequeDto> UpdateChequeStatusAsync(long chequeId, string status, long actorId, CancellationToken ct = default)
    {
        var cheque = await db.Cheques.FirstOrDefaultAsync(c => c.Id == chequeId, ct)
            ?? throw new AriaDomainException("CHEQUE_NOT_FOUND", "چک یافت نشد.", 404);

        if (!Enum.TryParse<ChequeStatus>(status, true, out var parsed))
            throw new AriaDomainException("INVALID_CHEQUE_STATUS", "وضعیت چک نامعتبر است.", 400);

        var prev = cheque.Status;
        cheque.Status = parsed;

        if (parsed == ChequeStatus.Cleared && prev != ChequeStatus.Cleared && cheque.BankAccountId.HasValue)
        {
            var bank = await db.BankAccounts.FirstOrDefaultAsync(b => b.Id == cheque.BankAccountId.Value, ct);
            if (bank is not null)
            {
                bank.CurrentBalance += cheque.Direction == ChequeDirection.Receivable ? cheque.Amount : -cheque.Amount;
            }
        }

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("CHEQUE_STATUS_UPDATED", "Cheque", cheque.Id.ToString(),
            new { status = prev.ToString() }, new { status = parsed.ToString() }, userId: actorId, ct: ct);

        return new ChequeDto(cheque.Id, cheque.Direction.ToString(), cheque.ChequeNumber, cheque.SayadId, cheque.BankName, cheque.Amount, cheque.DueDate, cheque.CounterpartyName, cheque.Status.ToString());
    }

    public async Task<SalesReturnDto> CreateSalesReturnAsync(CreateSalesReturnRequest req, long actorId, CancellationToken ct = default)
    {
        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == req.OrderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        if (order.Status != OrderStatus.Settled)
            throw new AriaDomainException("ORDER_NOT_SETTLED", "مرجوعی فروش فقط برای سفارش‌های تسویه‌شده مجاز است.", 400);

        var ret = new SalesReturn
        {
            OrderId = order.Id,
            ReturnDate = clock.GetCurrentBusinessDate(),
            RefundMethod = req.RefundMethod,
            Reason = req.Reason,
            CreatedBy = actorId,
            CreatedAt = clock.UtcNow
        };

        long subRefund = 0;
        long taxRefund = 0;

        foreach (var lineReq in req.Items)
        {
            var orderItem = order.Items.FirstOrDefault(i => i.Id == lineReq.OrderItemId)
                ?? throw new AriaDomainException("ORDER_ITEM_NOT_FOUND", "ردیف سفارش یافت نشد.", 404);

            if (lineReq.Quantity <= 0 || lineReq.Quantity > orderItem.Quantity)
                throw new AriaDomainException("INVALID_RETURN_QTY", "تعداد مرجوعی نامعتبر است.", 400);

            var ratio = lineReq.Quantity / orderItem.Quantity;
            var lineAmount = OrderPriceCalculator.RoundHalfUp(orderItem.LineTotal * ratio);
            // Preserves historical VAT stored on the original order item!
            var lineTax = OrderPriceCalculator.RoundHalfUp(orderItem.TaxAmount * ratio);

            subRefund += lineAmount;
            taxRefund += lineTax;

            ret.Items.Add(new SalesReturnItem
            {
                OrderItemId = orderItem.Id,
                Quantity = lineReq.Quantity,
                Amount = lineAmount,
                TaxAmount = lineTax
            });
        }

        ret.SubtotalRefunded = subRefund;
        ret.TaxRefunded = taxRefund;
        ret.TotalRefunded = order.TaxMode == TaxMode.Exclusive ? subRefund + taxRefund : subRefund;
        db.SalesReturns.Add(ret);

        db.CashBankTransactions.Add(new CashBankTransaction
        {
            TransactionDate = clock.UtcNow,
            BusinessDate = ret.ReturnDate,
            AccountType = LedgerAccountType.CashRegister,
            Direction = LedgerDirection.Out,
            Category = "SALE_RETURN",
            Amount = ret.TotalRefunded,
            ReferenceType = "SalesReturn",
            Description = $"مرجوعی سفارش #{order.OrderNumber}",
            CreatedBy = actorId
        });

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("SALES_RETURN_CREATED", "SalesReturn", ret.Id.ToString(),
            after: new { ret.OrderId, ret.SubtotalRefunded, ret.TaxRefunded, ret.TotalRefunded }, userId: actorId, reason: req.Reason, ct: ct);

        return new SalesReturnDto(ret.Id, ret.OrderId, ret.ReturnDate, ret.SubtotalRefunded, ret.TaxRefunded, ret.TotalRefunded, ret.RefundMethod, ret.Reason);
    }

    public async Task<VatReportDto> CreateVatReportAsync(CreateVatReportRequest req, long actorId, CancellationToken ct = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.Status == OrderStatus.Settled && o.BusinessDate >= req.FromDate && o.BusinessDate <= req.ToDate)
            .ToListAsync(ct);

        long grossSales = orders.Sum(o => o.Subtotal - o.OrderDiscountAmount);
        long taxableSales = orders.SelectMany(o => o.Items).Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided && i.IsTaxable).Sum(i => i.LineTotal);
        long exemptSales = orders.SelectMany(o => o.Items).Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided && !i.IsTaxable).Sum(i => i.LineTotal);
        long salesVat = orders.Sum(o => o.TaxAmount);

        var returnsVat = await db.SalesReturns.AsNoTracking()
            .Where(r => r.ReturnDate >= req.FromDate && r.ReturnDate <= req.ToDate)
            .SumAsync(r => r.TaxRefunded, ct);

        var expenseVat = await db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= req.FromDate && e.ExpenseDate <= req.ToDate)
            .SumAsync(e => e.TaxAmount, ct);

        var purchaseVat = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.Status == PurchaseOrderStatus.Received && p.OrderDate >= req.FromDate && p.OrderDate <= req.ToDate)
            .SumAsync(p => p.TaxAmount, ct);

        var inputCredit = expenseVat + purchaseVat;
        var netPayable = Math.Max(0, (salesVat - returnsVat) - inputCredit);

        var report = new VatReport
        {
            PeriodName = req.PeriodName.Trim(),
            FromDate = req.FromDate,
            ToDate = req.ToDate,
            GrossSales = grossSales,
            TaxableSales = taxableSales,
            ExemptSales = exemptSales,
            SalesVatCollected = salesVat,
            ReturnsVatDeducted = returnsVat,
            PurchaseVatCredit = inputCredit,
            NetVatPayable = netPayable,
            Status = VatReportStatus.Finalized,
            CreatedAt = clock.UtcNow
        };
        db.VatReports.Add(report);
        await db.SaveChangesAsync(ct);

        return MapVatReport(report);
    }

    public async Task<VatReportDto> PayVatReportAsync(long reportId, long? bankAccountId, long actorId, CancellationToken ct = default)
    {
        var report = await db.VatReports.FirstOrDefaultAsync(v => v.Id == reportId, ct)
            ?? throw new AriaDomainException("VAT_REPORT_NOT_FOUND", "گزارش ارزش افزوده یافت نشد.", 404);

        if (report.Status == VatReportStatus.Paid)
            throw new AriaDomainException("VAT_ALREADY_PAID", "این گزارش مالیاتی قبلاً پرداخت شده است.", 400);

        var tx = new CashBankTransaction
        {
            TransactionDate = clock.UtcNow,
            BusinessDate = clock.GetCurrentBusinessDate(),
            AccountType = bankAccountId.HasValue ? LedgerAccountType.Bank : LedgerAccountType.CashRegister,
            BankAccountId = bankAccountId,
            Direction = LedgerDirection.Out,
            Category = "TAX_PAYMENT",
            Amount = report.NetVatPayable,
            ReferenceType = "VatReport",
            ReferenceId = report.Id,
            Description = $"پرداخت مالیات ارزش افزوده {report.PeriodName}",
            CreatedBy = actorId
        };
        db.CashBankTransactions.Add(tx);
        await db.SaveChangesAsync(ct);

        report.Status = VatReportStatus.Paid;
        report.PaidAt = clock.UtcNow;
        report.PaymentTransactionId = tx.Id;
        await db.SaveChangesAsync(ct);

        return MapVatReport(report);
    }

    public async Task<DashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var today = clock.GetCurrentBusinessDate();
        var settledToday = await db.Orders.AsNoTracking()
            .Where(o => o.BusinessDate == today && o.Status == OrderStatus.Settled)
            .ToListAsync(ct);

        var todaySales = settledToday.Sum(o => o.TotalAmount);
        var orderCount = settledToday.Count;
        var avg = orderCount > 0 ? todaySales / orderCount : 0;

        var settledIds = settledToday.Select(o => o.Id).ToList();
        var payments = await db.Payments.AsNoTracking()
            .Where(p => settledIds.Contains(p.OrderId) && p.Status == PaymentStatus.Completed)
            .ToListAsync(ct);

        var openCount = await db.Orders.CountAsync(o => o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled, ct);
        var occTables = await db.DiningTables.CountAsync(t => t.Status == TableStatus.Occupied, ct);

        return new DashboardDto(
            today,
            todaySales,
            orderCount,
            avg,
            payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount),
            payments.Where(p => p.Method == PaymentMethod.PosCard).Sum(p => p.Amount),
            payments.Where(p => p.Method == PaymentMethod.Online).Sum(p => p.Amount),
            openCount,
            occTables);
    }

    public async Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(int days = 7, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 90);
        var toDate = clock.GetCurrentBusinessDate();
        var fromDate = toDate.AddDays(-(days - 1));
        var prevFrom = fromDate.AddDays(-days);
        var prevTo = fromDate.AddDays(-1);

        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Include(o => o.Payments)
            .Where(o => o.Status == OrderStatus.Settled && o.BusinessDate >= fromDate && o.BusinessDate <= toDate)
            .ToListAsync(ct);

        var prevNetSales = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Settled && o.BusinessDate >= prevFrom && o.BusinessDate <= prevTo)
            .SumAsync(o => o.TotalAmount, ct);

        var expenses = await db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= fromDate && e.ExpenseDate <= toDate)
            .ToListAsync(ct);

        var returns = await db.SalesReturns.AsNoTracking()
            .Where(r => r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ToListAsync(ct);

        var netSales = orders.Sum(o => o.TotalAmount) - returns.Sum(r => r.TotalRefunded);
        var growthPct = prevNetSales > 0 ? Math.Round((decimal)(netSales - prevNetSales) * 100m / prevNetSales, 1) : 0m;
        var orderCount = orders.Count;
        var avgTicket = orderCount > 0 ? netSales / orderCount : 0;
        var totalExpenses = expenses.Sum(e => e.Amount);
        var operatingProfit = (orders.Sum(o => o.Subtotal - o.OrderDiscountAmount) - returns.Sum(r => r.SubtotalRefunded)) - totalExpenses;
        var vatCollected = orders.Sum(o => o.TaxAmount) - returns.Sum(r => r.TaxRefunded);
        var totalDiscountsAndVoids = orders.Sum(o => o.OrderDiscountAmount + o.ItemDiscountTotal);

        var openOrdersCount = await db.Orders.CountAsync(o => o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled, ct);
        var occupiedTablesCount = await db.DiningTables.CountAsync(t => t.Status == TableStatus.Occupied, ct);

        // 1. Daily Sales Trend + 7. Revenue vs Expenses
        var salesByDate = orders.GroupBy(o => o.BusinessDate).ToDictionary(g => g.Key, g => (Total: g.Sum(x => x.TotalAmount), Count: g.Count()));
        var expByDate = expenses.GroupBy(e => e.ExpenseDate).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var dailyTrend = new List<ChartPointDto>(days);
        var revVsExp = new List<RevenueExpensePointDto>(days);
        for (var d = fromDate; d <= toDate; d = d.AddDays(1))
        {
            var jLabel = JalaliDateConverter.FormatJalaliDate(d)[5..]; // MM/DD in Persian digits
            var s = salesByDate.GetValueOrDefault(d);
            var ex = expByDate.GetValueOrDefault(d);
            dailyTrend.Add(new ChartPointDto(jLabel, s.Total, s.Count));
            revVsExp.Add(new RevenueExpensePointDto(jLabel, s.Total, ex));
        }

        // 2. Hourly Peak Sales (Tehran hour 0..23)
        var byHour = orders
            .GroupBy(o => JalaliDateConverter.ToTehranTime(o.SettledAt ?? o.CreatedAt).Hour)
            .ToDictionary(g => g.Key, g => (Total: g.Sum(x => x.TotalAmount), Count: g.Count()));
        var hourlyPeak = Enumerable.Range(0, 24)
            .Select(h =>
            {
                var v = byHour.GetValueOrDefault(h);
                return new ChartPointDto(PersianNumberNormalizer.ToPersianDigits($"{h:00}:00"), v.Total, v.Count);
            }).ToList();

        // 3. Payment Method Mix
        var completedPayments = orders.SelectMany(o => o.Payments).Where(p => p.Status == PaymentStatus.Completed).ToList();
        var paymentMix = new List<ChartPointDto>
        {
            new("نقدی", completedPayments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount)),
            new("کارتخوان (POS)", completedPayments.Where(p => p.Method == PaymentMethod.PosCard).Sum(p => p.Amount)),
            new("آنلاین", completedPayments.Where(p => p.Method == PaymentMethod.Online).Sum(p => p.Amount)),
            new("اعتباری / سایر", completedPayments.Where(p => p.Method is PaymentMethod.Credit or PaymentMethod.CardTransfer or PaymentMethod.Wallet or PaymentMethod.GiftCard).Sum(p => p.Amount))
        }.Where(x => x.Value > 0).ToList();

        // 4. Order Type Mix
        var orderTypeMix = new List<ChartPointDto>
        {
            new("سالن (حضوری)", orders.Where(o => o.OrderType == OrderType.DineIn).Sum(o => o.TotalAmount), orders.Count(o => o.OrderType == OrderType.DineIn)),
            new("بیرون‌بر", orders.Where(o => o.OrderType == OrderType.Takeaway).Sum(o => o.TotalAmount), orders.Count(o => o.OrderType == OrderType.Takeaway)),
            new("ارسالی", orders.Where(o => o.OrderType == OrderType.Delivery).Sum(o => o.TotalAmount), orders.Count(o => o.OrderType == OrderType.Delivery))
        }.Where(x => x.Value > 0 || x.Count > 0).ToList();

        // 5. Top 10 Selling Items
        var activeLines = orders.SelectMany(o => o.Items).Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided).ToList();
        var topItems = activeLines
            .GroupBy(i => i.ItemNameSnapshot)
            .Select(g => new ChartPointDto(g.Key, g.Sum(x => x.LineTotal), (int)Math.Round(g.Sum(x => x.Quantity))))
            .OrderByDescending(x => x.Value)
            .Take(10)
            .ToList();

        // 6. Sales by Menu Category
        var menuCatLookup = await db.MenuItems.AsNoTracking()
            .Include(m => m.Category)
            .Select(m => new { m.Id, CatName = m.Category.Name })
            .ToDictionaryAsync(x => x.Id, x => x.CatName, ct);

        var salesByCat = activeLines
            .GroupBy(i => menuCatLookup.GetValueOrDefault(i.MenuItemId, "سایر"))
            .Select(g => new ChartPointDto(g.Key, g.Sum(x => x.LineTotal), (int)Math.Round(g.Sum(x => x.Quantity))))
            .OrderByDescending(x => x.Value)
            .ToList();

        return new ExecutiveDashboardDto(
            days, fromDate, toDate,
            netSales, growthPct, orderCount, avgTicket, operatingProfit, vatCollected, totalDiscountsAndVoids,
            openOrdersCount, occupiedTablesCount,
            dailyTrend, hourlyPeak, paymentMix, orderTypeMix, topItems, salesByCat, revVsExp);
    }

    public async Task<ProfitLossDto> GetProfitLossAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var grossSales = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Settled && o.BusinessDate >= from && o.BusinessDate <= to)
            .SumAsync(o => o.Subtotal - o.OrderDiscountAmount, ct);

        var returns = await db.SalesReturns.AsNoTracking()
            .Where(r => r.ReturnDate >= from && r.ReturnDate <= to)
            .SumAsync(r => r.SubtotalRefunded, ct);

        var expenses = await db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= from && e.ExpenseDate <= to)
            .SumAsync(e => e.Amount, ct);

        var netSales = grossSales - returns;
        return new ProfitLossDto(from, to, grossSales, returns, netSales, expenses, netSales - expenses);
    }

    private static VatReportDto MapVatReport(VatReport r) =>
        new(r.Id, r.PeriodName, r.FromDate, r.ToDate, r.GrossSales, r.TaxableSales, r.ExemptSales,
            r.SalesVatCollected, r.ReturnsVatDeducted, r.PurchaseVatCredit, r.NetVatPayable, r.Status.ToString(), r.PaidAt);
}

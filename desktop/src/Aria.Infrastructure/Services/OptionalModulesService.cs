using Aria.Application.Abstractions;
using Aria.Contracts.Business;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Aria.Licensing;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class InventoryService(
    AriaDbContext db,
    IBusinessClock clock,
    ILicenseGuard licenseGuard) : IInventoryService
{
    public async Task<IReadOnlyList<InventoryItemDto>> GetItemsAsync(CancellationToken ct = default)
    {
        var items = await db.InventoryItems.AsNoTracking().Where(i => i.IsActive).OrderBy(i => i.Id).ToListAsync(ct);
        var stocks = await db.WarehouseStocks.AsNoTracking()
            .GroupBy(s => s.InventoryItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Qty, ct);

        return items.Select(i => new InventoryItemDto(i.Id, i.Code, i.Name, i.UnitName, i.MinStock, i.AverageCost, stocks.GetValueOrDefault(i.Id))).ToList();
    }

    public async Task<InventoryItemDto> CreateItemAsync(CreateInventoryItemRequest req, long actorId, CancellationToken ct = default)
    {
        var wh = await EnsureDefaultWarehouseAsync(ct);
        var item = new InventoryItem
        {
            Code = req.Code.Trim(),
            Name = req.Name.Trim(),
            UnitName = req.UnitName.Trim(),
            MinStock = req.MinStock,
            AverageCost = req.AverageCost,
            IsActive = true
        };
        db.InventoryItems.Add(item);
        await db.SaveChangesAsync(ct);

        db.WarehouseStocks.Add(new WarehouseStock
        {
            WarehouseId = wh.Id,
            InventoryItemId = item.Id,
            Quantity = req.InitialQuantity
        });
        if (req.InitialQuantity != 0)
        {
            db.StockMovements.Add(new StockMovement
            {
                WarehouseId = wh.Id,
                InventoryItemId = item.Id,
                Type = StockMovementType.Adjustment,
                QuantityDelta = req.InitialQuantity,
                UnitCost = req.AverageCost,
                Note = "موجودی اولیه",
                CreatedBy = actorId,
                CreatedAt = clock.UtcNow
            });
        }
        await db.SaveChangesAsync(ct);

        return new InventoryItemDto(item.Id, item.Code, item.Name, item.UnitName, item.MinStock, item.AverageCost, req.InitialQuantity);
    }

    public async Task SaveRecipeAsync(SaveMenuRecipeRequest req, long actorId, CancellationToken ct = default)
    {
        var existing = await db.MenuItemRecipes.Where(r => r.MenuItemId == req.MenuItemId).ToListAsync(ct);
        db.MenuItemRecipes.RemoveRange(existing);
        foreach (var line in req.Lines)
        {
            db.MenuItemRecipes.Add(new MenuItemRecipe
            {
                MenuItemId = req.MenuItemId,
                InventoryItemId = line.InventoryItemId,
                QuantityPerUnit = line.QuantityPerUnit,
                WastePercent = line.WastePercent
            });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task AdjustStockAsync(StockAdjustmentRequest req, long actorId, CancellationToken ct = default)
    {
        var whId = req.WarehouseId > 0 ? req.WarehouseId : (await EnsureDefaultWarehouseAsync(ct)).Id;
        var stock = await db.WarehouseStocks.FirstOrDefaultAsync(s => s.WarehouseId == whId && s.InventoryItemId == req.InventoryItemId, ct);
        if (stock is null)
        {
            stock = new WarehouseStock { WarehouseId = whId, InventoryItemId = req.InventoryItemId, Quantity = 0 };
            db.WarehouseStocks.Add(stock);
        }

        stock.Quantity += req.QuantityDelta;
        stock.RowVersion++;
        db.StockMovements.Add(new StockMovement
        {
            WarehouseId = whId,
            InventoryItemId = req.InventoryItemId,
            Type = Enum.TryParse<StockMovementType>(req.Type, true, out var t) ? t : StockMovementType.Adjustment,
            QuantityDelta = req.QuantityDelta,
            UnitCost = req.UnitCost,
            Note = req.Note,
            CreatedBy = actorId,
            CreatedAt = clock.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeductStockForOrderAsync(long orderId, long actorId, CancellationToken ct = default)
    {
        if (!await licenseGuard.IsModuleEnabledAsync(LicenseFeature.Inventory, ct))
            return;

        var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return;

        var wh = await EnsureDefaultWarehouseAsync(ct);
        var activeItems = order.Items.Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided).ToList();

        // Expand combos into component menu items for recipe deduction
        var menuIds = activeItems.Select(i => i.MenuItemId).Distinct().ToList();
        var combos = await db.MenuItemCombos.AsNoTracking()
            .Where(c => menuIds.Contains(c.ComboMenuItemId))
            .ToListAsync(ct);
        var comboMap = combos.GroupBy(c => c.ComboMenuItemId).ToDictionary(g => g.Key, g => g.ToList());

        var expandedDemand = new Dictionary<long, decimal>();
        foreach (var item in activeItems)
        {
            if (comboMap.TryGetValue(item.MenuItemId, out var comps) && comps.Count > 0)
            {
                foreach (var c in comps)
                    expandedDemand[c.ComponentMenuItemId] = expandedDemand.GetValueOrDefault(c.ComponentMenuItemId) + (item.Quantity * c.Quantity);
            }
            else
            {
                expandedDemand[item.MenuItemId] = expandedDemand.GetValueOrDefault(item.MenuItemId) + item.Quantity;
            }
        }

        var recipes = await db.MenuItemRecipes.AsNoTracking()
            .Where(r => expandedDemand.Keys.Contains(r.MenuItemId))
            .ToListAsync(ct);

        foreach (var recipe in recipes)
        {
            var soldQty = expandedDemand[recipe.MenuItemId];
            var deduct = soldQty * recipe.QuantityPerUnit * (1m + recipe.WastePercent / 100m);
            if (deduct <= 0) continue;

            var stock = await db.WarehouseStocks.FirstOrDefaultAsync(s => s.WarehouseId == wh.Id && s.InventoryItemId == recipe.InventoryItemId, ct);
            if (stock is null)
            {
                stock = new WarehouseStock { WarehouseId = wh.Id, InventoryItemId = recipe.InventoryItemId, Quantity = 0 };
                db.WarehouseStocks.Add(stock);
            }

            stock.Quantity -= deduct;
            stock.RowVersion++;
            db.StockMovements.Add(new StockMovement
            {
                WarehouseId = wh.Id,
                InventoryItemId = recipe.InventoryItemId,
                Type = StockMovementType.SaleOut,
                QuantityDelta = -deduct,
                ReferenceType = "Order",
                ReferenceId = order.Id,
                Note = $"کسر خودکار فروش سفارش #{order.OrderNumber}",
                CreatedBy = actorId,
                CreatedAt = clock.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<Warehouse> EnsureDefaultWarehouseAsync(CancellationToken ct)
    {
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault, ct);
        if (wh is not null) return wh;
        wh = new Warehouse { Name = "انبار اصلی", IsDefault = true, IsActive = true };
        db.Warehouses.Add(wh);
        await db.SaveChangesAsync(ct);
        return wh;
    }
}

public sealed class PurchasingService(
    AriaDbContext db,
    IBusinessClock clock,
    ILicenseGuard licenseGuard) : IPurchasingService
{
    public async Task<IReadOnlyList<SupplierDto>> GetSuppliersAsync(CancellationToken ct = default) =>
        await db.Suppliers.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Id)
            .Select(s => new SupplierDto(s.Id, s.Name, s.ContactPerson, s.Phone, s.TaxId, s.Balance))
            .ToListAsync(ct);

    public async Task<SupplierDto> CreateSupplierAsync(CreateSupplierRequest req, long actorId, CancellationToken ct = default)
    {
        var s = new Supplier
        {
            Name = req.Name.Trim(),
            ContactPerson = req.ContactPerson,
            Phone = req.Phone,
            TaxId = req.TaxId,
            IsActive = true
        };
        db.Suppliers.Add(s);
        await db.SaveChangesAsync(ct);
        return new SupplierDto(s.Id, s.Name, s.ContactPerson, s.Phone, s.TaxId, s.Balance);
    }

    public async Task<PurchaseOrderDto> CreatePurchaseOrderAsync(CreatePurchaseOrderRequest req, long actorId, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == req.SupplierId, ct)
            ?? throw new AriaDomainException("SUPPLIER_NOT_FOUND", "تأمین‌کننده یافت نشد.", 404);

        var po = new PurchaseOrder
        {
            PoNumber = $"PO-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
            SupplierId = supplier.Id,
            WarehouseId = req.WarehouseId,
            OrderDate = req.OrderDate,
            Status = PurchaseOrderStatus.Confirmed,
            DiscountAmount = req.DiscountAmount,
            TaxAmount = req.TaxAmount,
            Note = req.Note,
            CreatedAt = clock.UtcNow
        };

        long sub = 0;
        foreach (var it in req.Items)
        {
            var lineTotal = (long)Math.Round(it.Quantity * it.UnitCost, 0, MidpointRounding.AwayFromZero);
            sub += lineTotal;
            po.Items.Add(new PurchaseOrderItem
            {
                InventoryItemId = it.InventoryItemId,
                Description = it.Description,
                Quantity = it.Quantity,
                UnitCost = it.UnitCost,
                LineTotal = lineTotal
            });
        }

        po.Subtotal = sub;
        po.TotalAmount = Math.Max(0, sub - req.DiscountAmount) + req.TaxAmount;
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync(ct);

        return new PurchaseOrderDto(po.Id, po.PoNumber, supplier.Id, supplier.Name, po.OrderDate, po.Status.ToString(), po.Subtotal, po.TaxAmount, po.TotalAmount, po.PaidAmount);
    }

    public async Task<PurchaseOrderDto> ReceivePurchaseOrderAsync(long poId, long actorId, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.Include(p => p.Supplier).Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == poId, ct)
            ?? throw new AriaDomainException("PO_NOT_FOUND", "سفارش خرید یافت نشد.", 404);

        if (po.Status == PurchaseOrderStatus.Received)
            throw new AriaDomainException("PO_ALREADY_RECEIVED", "این سفارش خرید قبلاً دریافت شده است.", 400);

        po.Status = PurchaseOrderStatus.Received;
        po.Supplier.Balance += po.TotalAmount;

        if (await licenseGuard.IsModuleEnabledAsync(LicenseFeature.Inventory, ct))
        {
            var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault, ct);
            if (wh is null)
            {
                wh = new Warehouse { Name = "انبار اصلی", IsDefault = true, IsActive = true };
                db.Warehouses.Add(wh);
                await db.SaveChangesAsync(ct);
            }

            foreach (var line in po.Items.Where(i => i.InventoryItemId.HasValue))
            {
                var invId = line.InventoryItemId!.Value;
                var inv = await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == invId, ct);
                var stock = await db.WarehouseStocks.FirstOrDefaultAsync(s => s.WarehouseId == wh.Id && s.InventoryItemId == invId, ct);
                if (stock is null)
                {
                    stock = new WarehouseStock { WarehouseId = wh.Id, InventoryItemId = invId, Quantity = 0 };
                    db.WarehouseStocks.Add(stock);
                }

                // Weighted average cost update
                if (inv is not null && stock.Quantity + line.Quantity > 0)
                {
                    var prevVal = Math.Max(0, stock.Quantity) * inv.AverageCost;
                    var newVal = line.Quantity * line.UnitCost;
                    inv.AverageCost = (long)Math.Round((prevVal + newVal) / (Math.Max(0, stock.Quantity) + line.Quantity), 0, MidpointRounding.AwayFromZero);
                }

                stock.Quantity += line.Quantity;
                stock.RowVersion++;
                db.StockMovements.Add(new StockMovement
                {
                    WarehouseId = wh.Id,
                    InventoryItemId = invId,
                    Type = StockMovementType.PurchaseIn,
                    QuantityDelta = line.Quantity,
                    UnitCost = line.UnitCost,
                    ReferenceType = "PurchaseOrder",
                    ReferenceId = po.Id,
                    Note = $"رسید خرید {po.PoNumber}",
                    CreatedBy = actorId,
                    CreatedAt = clock.UtcNow
                });
            }
        }

        await db.SaveChangesAsync(ct);
        return new PurchaseOrderDto(po.Id, po.PoNumber, po.SupplierId, po.Supplier.Name, po.OrderDate, po.Status.ToString(), po.Subtotal, po.TaxAmount, po.TotalAmount, po.PaidAmount);
    }
}

public sealed class HrService(AriaDbContext db, IBusinessClock clock) : IHrService
{
    public async Task<IReadOnlyList<EmployeeDto>> GetEmployeesAsync(CancellationToken ct = default) =>
        await db.Employees.AsNoTracking().OrderBy(e => e.Id)
            .Select(e => new EmployeeDto(e.Id, e.FullName, e.NationalId, e.Phone, e.PositionTitle, e.EmploymentType.ToString(), e.BaseSalary, e.HourlyRate, e.IsActive))
            .ToListAsync(ct);

    public async Task<EmployeeDto> CreateEmployeeAsync(CreateEmployeeRequest req, long actorId, CancellationToken ct = default)
    {
        var e = new Employee
        {
            FullName = req.FullName.Trim(),
            NationalId = req.NationalId,
            Phone = req.Phone,
            PositionTitle = req.PositionTitle.Trim(),
            EmploymentType = Enum.TryParse<EmploymentType>(req.EmploymentType, true, out var et) ? et : EmploymentType.FullTime,
            BaseSalary = req.BaseSalary,
            HourlyRate = req.HourlyRate,
            HireDate = clock.GetCurrentBusinessDate(),
            IsActive = true
        };
        db.Employees.Add(e);
        await db.SaveChangesAsync(ct);
        return new EmployeeDto(e.Id, e.FullName, e.NationalId, e.Phone, e.PositionTitle, e.EmploymentType.ToString(), e.BaseSalary, e.HourlyRate, e.IsActive);
    }

    public async Task RecordAttendanceAsync(RecordAttendanceRequest req, long actorId, CancellationToken ct = default)
    {
        db.AttendanceRecords.Add(new AttendanceRecord
        {
            EmployeeId = req.EmployeeId,
            WorkDate = req.WorkDate,
            CheckIn = req.CheckIn,
            CheckOut = req.CheckOut,
            Status = Enum.TryParse<AttendanceStatus>(req.Status, true, out var st) ? st : AttendanceStatus.Present,
            OvertimeMinutes = Math.Max(0, req.OvertimeMinutes)
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<PayrollRunDto> CreatePayrollRunAsync(CreatePayrollRunRequest req, long actorId, CancellationToken ct = default)
    {
        var employees = await db.Employees.AsNoTracking().Where(e => e.IsActive).ToListAsync(ct);
        var attendance = await db.AttendanceRecords.AsNoTracking()
            .Where(a => a.WorkDate >= req.FromDate && a.WorkDate <= req.ToDate)
            .ToListAsync(ct);

        var run = new PayrollRun
        {
            PeriodName = req.PeriodName.Trim(),
            FromDate = req.FromDate,
            ToDate = req.ToDate,
            CreatedAt = clock.UtcNow
        };

        long totalNet = 0;
        foreach (var emp in employees)
        {
            var empAtt = attendance.Where(a => a.EmployeeId == emp.Id).ToList();
            var overtimeMins = empAtt.Sum(a => a.OvertimeMinutes);
            var overtimePay = (long)Math.Round((overtimeMins / 60m) * req.OvertimeHourlyRate, 0, MidpointRounding.AwayFromZero);
            var basePay = emp.BaseSalary;
            var net = basePay + overtimePay;
            totalNet += net;

            run.Items.Add(new PayrollItem
            {
                EmployeeId = emp.Id,
                BasePay = basePay,
                OvertimePay = overtimePay,
                NetPay = net
            });
        }

        run.TotalNetPay = totalNet;
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync(ct);

        return new PayrollRunDto(run.Id, run.PeriodName, run.FromDate, run.ToDate, run.TotalNetPay, run.IsPaid, run.Items.Count);
    }

    public async Task<PayrollRunDto> MarkPayrollPaidAsync(long runId, long? bankAccountId, long actorId, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.Include(r => r.Items).FirstOrDefaultAsync(r => r.Id == runId, ct)
            ?? throw new AriaDomainException("PAYROLL_NOT_FOUND", "لیست حقوق یافت نشد.", 404);

        run.IsPaid = true;
        db.CashBankTransactions.Add(new CashBankTransaction
        {
            TransactionDate = clock.UtcNow,
            BusinessDate = clock.GetCurrentBusinessDate(),
            AccountType = bankAccountId.HasValue ? LedgerAccountType.Bank : LedgerAccountType.CashRegister,
            BankAccountId = bankAccountId,
            Direction = LedgerDirection.Out,
            Category = "PAYROLL",
            Amount = run.TotalNetPay,
            ReferenceType = "PayrollRun",
            ReferenceId = run.Id,
            Description = $"پرداخت حقوق {run.PeriodName}",
            CreatedBy = actorId
        });
        await db.SaveChangesAsync(ct);

        return new PayrollRunDto(run.Id, run.PeriodName, run.FromDate, run.ToDate, run.TotalNetPay, run.IsPaid, run.Items.Count);
    }
}

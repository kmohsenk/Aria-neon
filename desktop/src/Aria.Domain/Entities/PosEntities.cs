using Aria.Domain.Pricing;

namespace Aria.Domain.Entities;

public enum MenuUnitType { Piece = 1, WeightKg = 2 }
public enum TableShape { Rect = 1, Circle = 2, Square = 3 }
public enum TableStatus { Free = 1, Occupied = 2, Cleaning = 3, Disabled = 4 }
public enum ShiftStatus { Open = 1, Closed = 2 }
public enum OrderSource { Pos = 1, WaiterApp = 2, OnlineCloud = 3 }
public enum OrderType { DineIn = 1, Takeaway = 2, Delivery = 3 }
public enum OrderStatus { Draft = 0, Open = 1, InKitchen = 2, Ready = 3, Served = 4, Settled = 5, Cancelled = 6 }
public enum OrderItemKitchenStatus { Pending = 1, Sent = 2, Preparing = 3, Ready = 4, Served = 5, Voided = 6 }
public enum SplitGroupStatus { Unpaid = 1, Paid = 2 }
public enum PaymentMethod { Cash = 1, PosCard = 2, CardTransfer = 3, Credit = 4, Wallet = 5, GiftCard = 6, Online = 7 }
public enum PaymentStatus { Completed = 1, Voided = 2, Refunded = 3 }

public sealed class KitchenStation
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long? PrinterId { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class MenuCategory
{
    public long Id { get; set; }
    public long? ParentId { get; set; }
    public MenuCategory? Parent { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ImagePath { get; set; }
    public int SortOrder { get; set; }
    public TimeOnly? AvailableFromTime { get; set; }
    public TimeOnly? AvailableToTime { get; set; }
    public short AvailableDaysMask { get; set; } = 127; // Bitmask: bit 0=Sat .. bit 6=Fri
    public bool IsActive { get; set; } = true;
    public bool ShowOnline { get; set; } = true;
    public Guid? CloudId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MenuItem
{
    public long Id { get; set; }
    public long CategoryId { get; set; }
    public MenuCategory Category { get; set; } = null!;
    public long? KitchenStationId { get; set; }
    public KitchenStation? KitchenStation { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public long BasePrice { get; set; } // Rial
    public MenuUnitType UnitType { get; set; } = MenuUnitType.Piece;
    public bool IsCombo { get; set; }
    public bool IsTaxable { get; set; } = true;
    public decimal? TaxRateOverride { get; set; }
    public string? MoadianCommodityId { get; set; }
    public int PrepTimeMinutes { get; set; } = 15;
    public string? ImagePath { get; set; }
    public TimeOnly? AvailableFromTime { get; set; }
    public TimeOnly? AvailableToTime { get; set; }
    public short AvailableDaysMask { get; set; } = 127;
    public bool IsAvailable { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public bool ShowOnline { get; set; } = true;
    public long? OnlinePrice { get; set; }
    public int SortOrder { get; set; }
    public Guid? CloudId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }

    public ICollection<MenuItemAddonGroup> AddonGroups { get; set; } = new List<MenuItemAddonGroup>();
    public ICollection<MenuItemCombo> ComboComponents { get; set; } = new List<MenuItemCombo>();
}

public sealed class MenuItemCombo
{
    public long Id { get; set; }
    public long ComboMenuItemId { get; set; }
    public MenuItem ComboMenuItem { get; set; } = null!;
    public long ComponentMenuItemId { get; set; }
    public MenuItem ComponentMenuItem { get; set; } = null!;
    public decimal Quantity { get; set; } = 1m;
}

public sealed class AddonGroup
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsRequired { get; set; }
    public int MinSelect { get; set; }
    public int MaxSelect { get; set; } = 1;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<Addon> Addons { get; set; } = new List<Addon>();
}

public sealed class Addon
{
    public long Id { get; set; }
    public long GroupId { get; set; }
    public AddonGroup Group { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public long PriceDelta { get; set; } // Rial
    public bool IsAvailable { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class MenuItemAddonGroup
{
    public long MenuItemId { get; set; }
    public MenuItem MenuItem { get; set; } = null!;
    public long AddonGroupId { get; set; }
    public AddonGroup AddonGroup { get; set; } = null!;
    public int SortOrder { get; set; }
}

public sealed class DiningSection
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<DiningTable> Tables { get; set; } = new List<DiningTable>();
}

public sealed class DiningTable
{
    public long Id { get; set; }
    public long SectionId { get; set; }
    public DiningSection Section { get; set; } = null!;
    public string Number { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Capacity { get; set; } = 4;
    public TableShape Shape { get; set; } = TableShape.Rect;
    public int PosX { get; set; }
    public int PosY { get; set; }
    public int Width { get; set; } = 100;
    public int Height { get; set; } = 100;
    public TableStatus Status { get; set; } = TableStatus.Free;
    public long? ActiveOrderId { get; set; }
    public bool BillRequested { get; set; }
    public bool IsActive { get; set; } = true;
    public int RowVersion { get; set; } = 1;
}

public sealed class CashShift
{
    public long Id { get; set; }
    public long OpenedBy { get; set; }
    public long? ClosedBy { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }
    public long OpeningCash { get; set; }
    public long CashInTotal { get; set; }
    public long CashOutTotal { get; set; }
    public long ExpectedCash { get; set; }
    public long? ActualCash { get; set; }
    public long? CashVariance { get; set; }
    public long ExpectedPosTotal { get; set; }
    public long? ActualPosTotal { get; set; }
    public long? PosVariance { get; set; }
    public ShiftStatus Status { get; set; } = ShiftStatus.Open;
    public string? Note { get; set; }
}

public sealed class Order
{
    public long Id { get; set; }
    public int OrderNumber { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateOnly BusinessDate { get; set; }
    public long ShiftId { get; set; }
    public CashShift Shift { get; set; } = null!;
    public OrderSource Source { get; set; } = OrderSource.Pos;
    public Guid? CloudOrderId { get; set; }
    public OrderType OrderType { get; set; } = OrderType.DineIn;
    public OrderStatus Status { get; set; } = OrderStatus.Open;
    public long? TableId { get; set; }
    public DiningTable? Table { get; set; }
    public long? CustomerId { get; set; }
    public long? WaiterId { get; set; }
    public string? DeliveryAddress { get; set; }
    public long DeliveryFee { get; set; }

    public long Subtotal { get; set; }
    public long ItemDiscountTotal { get; set; }
    public long OrderDiscountAmount { get; set; }
    public DiscountType OrderDiscountType { get; set; } = DiscountType.Fixed;
    public decimal OrderDiscountPercent { get; set; }
    public string? OrderDiscountReason { get; set; }
    public long? CouponId { get; set; }
    public decimal ServiceChargeRate { get; set; }
    public long ServiceChargeAmount { get; set; }
    public bool TaxEnabled { get; set; } = true;
    public TaxMode TaxMode { get; set; } = TaxMode.Exclusive;
    public decimal TaxRate { get; set; } = 10m;
    public long TaxAmount { get; set; }
    public long TipAmount { get; set; }
    public long RoundingAdjustment { get; set; }
    public long TotalAmount { get; set; }
    public long PaidAmount { get; set; }

    public bool IsSplit { get; set; }
    public SplitMode? SplitMode { get; set; }
    public int PrintCount { get; set; }
    public string? Note { get; set; }
    public long CreatedBy { get; set; }
    public long? SettledBy { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int RowVersion { get; set; } = 1;

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public ICollection<OrderSplitGroup> SplitGroups { get; set; } = new List<OrderSplitGroup>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}

public sealed class OrderItem
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public long MenuItemId { get; set; }
    public string ItemNameSnapshot { get; set; } = string.Empty;
    public long? KitchenStationId { get; set; }
    public decimal Quantity { get; set; }
    public long UnitPrice { get; set; }
    public long AddonsUnitTotal { get; set; }
    public long DiscountAmount { get; set; }
    public bool IsTaxable { get; set; } = true;
    public decimal TaxRate { get; set; }
    public long TaxAmount { get; set; }
    public long LineTotal { get; set; }
    public OrderItemKitchenStatus KitchenStatus { get; set; } = OrderItemKitchenStatus.Pending;
    public string? Note { get; set; }
    public DateTimeOffset? SentToKitchenAt { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
    public long? VoidedBy { get; set; }

    public ICollection<OrderItemAddon> Addons { get; set; } = new List<OrderItemAddon>();
}

public sealed class OrderItemAddon
{
    public long Id { get; set; }
    public long OrderItemId { get; set; }
    public OrderItem OrderItem { get; set; } = null!;
    public long AddonId { get; set; }
    public string AddonNameSnapshot { get; set; } = string.Empty;
    public long PriceDelta { get; set; }
}

public sealed class OrderSplitGroup
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int GroupIndex { get; set; }
    public string Label { get; set; } = string.Empty;
    public long Subtotal { get; set; }
    public long DiscountShare { get; set; }
    public long ServiceChargeShare { get; set; }
    public long TaxShare { get; set; }
    public long TipShare { get; set; }
    public long RoundingShare { get; set; }
    public long FinalTotal { get; set; }
    public long PaidAmount { get; set; }
    public SplitGroupStatus Status { get; set; } = SplitGroupStatus.Unpaid;

    public ICollection<OrderSplitAssignment> Assignments { get; set; } = new List<OrderSplitAssignment>();
}

public sealed class OrderSplitAssignment
{
    public long Id { get; set; }
    public long SplitGroupId { get; set; }
    public OrderSplitGroup SplitGroup { get; set; } = null!;
    public long OrderItemId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public decimal AssignedQuantity { get; set; }
    public bool IsShared { get; set; }
    public int ShareDenominator { get; set; } = 1;
    public long Amount { get; set; }
}

public sealed class Payment
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public long? SplitGroupId { get; set; }
    public long ShiftId { get; set; }
    public PaymentMethod Method { get; set; }
    public long Amount { get; set; }
    public long? BankAccountId { get; set; }
    public long? PosTerminalId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? TraceNumber { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Completed;
    public DateTimeOffset PaidAt { get; set; } = DateTimeOffset.UtcNow;
    public long CreatedBy { get; set; }
}

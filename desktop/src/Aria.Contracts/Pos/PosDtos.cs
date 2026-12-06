namespace Aria.Contracts.Pos;

// Menu & Stations
public sealed record KitchenStationDto(long Id, string Name, long? PrinterId, int SortOrder, bool IsActive);
public sealed record UpsertKitchenStationRequest(string Name, long? PrinterId, int SortOrder, bool IsActive = true);

public sealed record MenuCategoryDto(
    long Id, long? ParentId, string Name, string? Description, string? ImagePath, int SortOrder,
    TimeOnly? AvailableFromTime, TimeOnly? AvailableToTime, short AvailableDaysMask, bool IsActive, bool ShowOnline);

public sealed record UpsertMenuCategoryRequest(
    long? ParentId, string Name, string? Description, string? ImagePath, int SortOrder,
    TimeOnly? AvailableFromTime = null, TimeOnly? AvailableToTime = null, short AvailableDaysMask = 127,
    bool IsActive = true, bool ShowOnline = true);

public sealed record ComboComponentDto(long ComponentMenuItemId, string ComponentName, decimal Quantity);
public sealed record ComboComponentInput(long ComponentMenuItemId, decimal Quantity);

public sealed record AddonDto(long Id, long GroupId, string Name, long PriceDelta, bool IsAvailable, int SortOrder);
public sealed record AddonGroupDto(long Id, string Name, bool IsRequired, int MinSelect, int MaxSelect, int SortOrder, bool IsActive, IReadOnlyList<AddonDto> Addons);
public sealed record UpsertAddonInput(long? Id, string Name, long PriceDelta, bool IsAvailable = true, int SortOrder = 0);
public sealed record UpsertAddonGroupRequest(string Name, bool IsRequired, int MinSelect, int MaxSelect, int SortOrder, bool IsActive, IReadOnlyList<UpsertAddonInput> Addons);

public sealed record MenuItemDto(
    long Id, long CategoryId, long? KitchenStationId, string? Code, string Name, string? Description,
    long BasePrice, string UnitType, bool IsCombo, bool IsTaxable, decimal? TaxRateOverride,
    string? MoadianCommodityId, int PrepTimeMinutes, string? ImagePath,
    TimeOnly? AvailableFromTime, TimeOnly? AvailableToTime, short AvailableDaysMask,
    bool IsAvailable, bool IsActive, bool ShowOnline, long? OnlinePrice, int SortOrder,
    IReadOnlyList<long> AddonGroupIds, IReadOnlyList<ComboComponentDto> ComboComponents);

public sealed record UpsertMenuItemRequest(
    long CategoryId, long? KitchenStationId, string? Code, string Name, string? Description,
    long BasePrice, string UnitType = "Piece", bool IsCombo = false, bool IsTaxable = true,
    decimal? TaxRateOverride = null, string? MoadianCommodityId = null, int PrepTimeMinutes = 15,
    string? ImagePath = null, TimeOnly? AvailableFromTime = null, TimeOnly? AvailableToTime = null,
    short AvailableDaysMask = 127, bool IsAvailable = true, bool IsActive = true,
    bool ShowOnline = true, long? OnlinePrice = null, int SortOrder = 0,
    IReadOnlyList<long>? AddonGroupIds = null, IReadOnlyList<ComboComponentInput>? ComboComponents = null);

public sealed record ToggleAvailabilityRequest(bool IsAvailable);

// Dining Sections & Tables
public sealed record DiningSectionDto(long Id, string Name, int SortOrder, bool IsActive);
public sealed record UpsertDiningSectionRequest(string Name, int SortOrder, bool IsActive = true);

public sealed record DiningTableDto(
    long Id, long SectionId, string Number, string Name, int Capacity, string Shape,
    int PosX, int PosY, int Width, int Height, string Status, long? ActiveOrderId, bool BillRequested, bool IsActive);

public sealed record UpsertDiningTableRequest(
    long SectionId, string Number, string Name, int Capacity, string Shape = "Rect",
    int PosX = 0, int PosY = 0, int Width = 100, int Height = 100, bool IsActive = true);

public sealed record FloorMapTablePosition(long TableId, int PosX, int PosY, int Width, int Height, string Shape);
public sealed record SaveFloorMapRequest(IReadOnlyList<FloorMapTablePosition> Positions);
public sealed record ChangeTableStatusRequest(string Status);
public sealed record TransferTableRequest(long FromTableId, long ToTableId);
public sealed record MergeTablesRequest(long SourceTableId, long TargetTableId);

// Shifts
public sealed record OpenShiftRequest(long OpeningCash, string? Note = null);
public sealed record ShiftCashMovementRequest(bool IsCashIn, long Amount, string Reason);
public sealed record CloseShiftRequest(long ActualCash, long ActualPosTotal, string? Note = null);

public sealed record CashShiftDto(
    long Id, long OpenedBy, long? ClosedBy, DateOnly BusinessDate, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt,
    long OpeningCash, long CashInTotal, long CashOutTotal,
    long ExpectedCash, long? ActualCash, long? CashVariance,
    long ExpectedPosTotal, long? ActualPosTotal, long? PosVariance,
    string Status, string? Note);

// Orders, Split Bill (Dongi) & Settlement
public sealed record CreateOrderRequest(
    string OrderType,
    long? TableId = null,
    long? CustomerId = null,
    string? DeliveryAddress = null,
    long DeliveryFee = 0,
    string? Note = null);

public sealed record AddOrderItemRequest(
    long MenuItemId,
    decimal Quantity = 1m,
    IReadOnlyList<long>? AddonIds = null,
    long DiscountAmount = 0,
    string? Note = null);

public sealed record UpdateOrderItemRequest(decimal Quantity, long DiscountAmount = 0, string? Note = null, string? Reason = null, string? ManagerPin = null);
public sealed record VoidOrderItemRequest(string Reason, string? ManagerPin = null);
public sealed record CancelOrderRequest(string Reason, string? ManagerPin = null);

public sealed record SendToKitchenResponse(
    long OrderId,
    int OrderNumber,
    bool IsAdditionalRound,
    IReadOnlyList<KitchenDispatchedItemDto> DispatchedItems);

public sealed record KitchenDispatchedItemDto(
    long OrderItemId,
    long? KitchenStationId,
    string ItemName,
    decimal Quantity,
    string? Note,
    IReadOnlyList<string> Addons);

public sealed record OrderItemAddonDto(long AddonId, string Name, long PriceDelta);

public sealed record OrderItemDto(
    long Id, long MenuItemId, string ItemName, long? KitchenStationId, decimal Quantity,
    long UnitPrice, long AddonsUnitTotal, long DiscountAmount, bool IsTaxable, decimal TaxRate,
    long TaxAmount, long LineTotal, string KitchenStatus, string? Note,
    IReadOnlyList<OrderItemAddonDto> Addons);

public sealed record OrderSplitAssignmentDto(long OrderItemId, string DisplayName, decimal AssignedQuantity, bool IsShared, int ShareDenominator, long Amount);

public sealed record OrderSplitGroupDto(
    long Id, int GroupIndex, string Label, long Subtotal, long DiscountShare, long ServiceChargeShare,
    long TaxShare, long TipShare, long RoundingShare, long FinalTotal, long PaidAmount, string Status,
    IReadOnlyList<OrderSplitAssignmentDto> Assignments);

public sealed record PaymentDto(long Id, long? SplitGroupId, string Method, long Amount, long? BankAccountId, long? PosTerminalId, string? ReferenceNumber, DateTimeOffset PaidAt);

public sealed record OrderDto(
    long Id, int OrderNumber, string? InvoiceNumber, DateOnly BusinessDate, long ShiftId,
    string Source, string OrderType, string Status, long? TableId, long? CustomerId, long? WaiterId,
    string? DeliveryAddress, long DeliveryFee,
    long Subtotal, long ItemDiscountTotal, long OrderDiscountAmount, string OrderDiscountType, decimal OrderDiscountPercent, string? OrderDiscountReason,
    decimal ServiceChargeRate, long ServiceChargeAmount, bool TaxEnabled, string TaxMode, decimal TaxRate, long TaxAmount,
    long TipAmount, long RoundingAdjustment, long TotalAmount, long PaidAmount,
    bool IsSplit, string? SplitMode, string? Note, DateTimeOffset CreatedAt, DateTimeOffset? SettledAt,
    IReadOnlyList<OrderItemDto> Items, IReadOnlyList<OrderSplitGroupDto> SplitGroups, IReadOnlyList<PaymentDto> Payments);

public sealed record OrderTotalsAdjustmentRequest(
    string DiscountType = "Fixed",
    long DiscountValue = 0,
    decimal DiscountPercent = 0,
    string? DiscountReason = null,
    decimal ServiceChargeRate = 0,
    bool TaxEnabled = true,
    long TipAmount = 0,
    string? ManagerPin = null);

public sealed record SplitGroupInputDto(string Label, IReadOnlyList<SplitItemAssignDto>? Assignments = null, long? CustomAmount = null);
public sealed record SplitItemAssignDto(long OrderItemId, decimal Quantity);
public sealed record SplitSharedInputDto(long OrderItemId, decimal Quantity, IReadOnlyList<int>? ParticipantGroupIndices = null);
public sealed record SplitOrderRequest(string Mode, IReadOnlyList<SplitGroupInputDto> Groups, IReadOnlyList<SplitSharedInputDto>? SharedItems = null);

public sealed record SettlementPaymentInput(
    string Method,
    long Amount,
    long? BankAccountId = null,
    long? PosTerminalId = null,
    string? ReferenceNumber = null,
    string? TraceNumber = null);

public sealed record SettleOrderRequest(
    IReadOnlyList<long> OrderIds,
    long? SplitGroupId = null,
    long? CustomerId = null,
    OrderTotalsAdjustmentRequest? Adjustments = null,
    IReadOnlyList<SettlementPaymentInput> Payments = null!);

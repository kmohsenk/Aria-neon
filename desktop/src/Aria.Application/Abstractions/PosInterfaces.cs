using Aria.Contracts.Pos;

namespace Aria.Application.Abstractions;

public interface IMenuService
{
    Task<IReadOnlyList<KitchenStationDto>> GetStationsAsync(CancellationToken ct = default);
    Task<KitchenStationDto> UpsertStationAsync(long? id, UpsertKitchenStationRequest req, long actorId, CancellationToken ct = default);

    Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(bool activeOnlyAtCurrentTime = false, CancellationToken ct = default);
    Task<MenuCategoryDto> UpsertCategoryAsync(long? id, UpsertMenuCategoryRequest req, long actorId, CancellationToken ct = default);

    Task<IReadOnlyList<AddonGroupDto>> GetAddonGroupsAsync(CancellationToken ct = default);
    Task<AddonGroupDto> UpsertAddonGroupAsync(long? id, UpsertAddonGroupRequest req, long actorId, CancellationToken ct = default);

    Task<IReadOnlyList<MenuItemDto>> GetMenuItemsAsync(long? categoryId = null, bool activeOnlyAtCurrentTime = false, CancellationToken ct = default);
    Task<MenuItemDto> UpsertMenuItemAsync(long? id, UpsertMenuItemRequest req, long actorId, CancellationToken ct = default);
    Task ToggleAvailabilityAsync(long itemId, bool isAvailable, long actorId, CancellationToken ct = default);
}

public interface ITableService
{
    Task<IReadOnlyList<DiningSectionDto>> GetSectionsAsync(CancellationToken ct = default);
    Task<DiningSectionDto> UpsertSectionAsync(long? id, UpsertDiningSectionRequest req, long actorId, CancellationToken ct = default);
    Task<IReadOnlyList<DiningTableDto>> GetTablesAsync(long? sectionId = null, CancellationToken ct = default);
    Task<DiningTableDto> UpsertTableAsync(long? id, UpsertDiningTableRequest req, long actorId, CancellationToken ct = default);
    Task SaveFloorMapAsync(SaveFloorMapRequest req, long actorId, CancellationToken ct = default);
    Task ChangeStatusAsync(long tableId, string status, long actorId, CancellationToken ct = default);
    Task TransferTableAsync(TransferTableRequest req, long actorId, CancellationToken ct = default);
    Task MergeTablesAsync(MergeTablesRequest req, long actorId, CancellationToken ct = default);
}

public interface IShiftService
{
    Task<CashShiftDto?> GetCurrentShiftAsync(CancellationToken ct = default);
    Task<CashShiftDto> OpenShiftAsync(OpenShiftRequest req, long actorId, CancellationToken ct = default);
    Task<CashShiftDto> RecordCashMovementAsync(ShiftCashMovementRequest req, long actorId, CancellationToken ct = default);
    Task<CashShiftDto> CloseShiftAsync(CloseShiftRequest req, long actorId, CancellationToken ct = default);
    Task<CashShiftDto> GetShiftReportAsync(long shiftId, CancellationToken ct = default);
}

public interface IOrderService
{
    Task<IReadOnlyList<OrderDto>> GetActiveOrdersAsync(CancellationToken ct = default);
    Task<OrderDto> GetOrderAsync(long orderId, CancellationToken ct = default);
    Task<OrderDto> CreateOrderAsync(CreateOrderRequest req, long actorId, CancellationToken ct = default);
    Task<OrderDto> AddItemAsync(long orderId, AddOrderItemRequest req, long actorId, CancellationToken ct = default);
    Task<OrderDto> UpdateItemAsync(long orderId, long itemId, UpdateOrderItemRequest req, long actorId, long actorRoleId, CancellationToken ct = default);
    Task<OrderDto> VoidItemAsync(long orderId, long itemId, VoidOrderItemRequest req, long actorId, long actorRoleId, CancellationToken ct = default);
    Task<SendToKitchenResponse> SendToKitchenAsync(long orderId, long actorId, CancellationToken ct = default);
    Task<OrderDto> CancelOrderAsync(long orderId, CancelOrderRequest req, long actorId, long actorRoleId, CancellationToken ct = default);
    Task<OrderDto> PreviewTotalsAsync(long orderId, OrderTotalsAdjustmentRequest req, CancellationToken ct = default);
    Task<OrderDto> ApplySplitAsync(long orderId, SplitOrderRequest req, long actorId, CancellationToken ct = default);
    Task<OrderDto> ClearSplitAsync(long orderId, long actorId, CancellationToken ct = default);
    Task<IReadOnlyList<OrderDto>> SettleAsync(SettleOrderRequest req, long actorId, long actorRoleId, CancellationToken ct = default);
}

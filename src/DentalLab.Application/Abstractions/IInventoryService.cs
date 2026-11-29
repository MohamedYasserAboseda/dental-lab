using DentalLab.Application.Inventory;

namespace DentalLab.Application.Abstractions;

public interface IInventoryService
{
    Task<IReadOnlyList<InventoryItemRow>> SearchAsync(string? term, bool lowStockOnly, CancellationToken ct = default);
    Task<InventoryItemRow?> GetAsync(int materialId, CancellationToken ct = default);
    Task<int> CreateItemAsync(InventoryItemInput input, CancellationToken ct = default);
    Task UpdateItemAsync(int materialId, InventoryItemInput input, CancellationToken ct = default);
    /// <summary>Permanently removes an item with no stock movements and no cases using it. Throws a ValidationException (MaterialHasHistory) when history exists; deactivate it instead.</summary>
    Task DeleteItemAsync(int materialId, CancellationToken ct = default);

    /// <summary>Stock in. Folds the unit cost into the moving average cost.</summary>
    Task ReceiveAsync(StockEntryInput input, CancellationToken ct = default);
    /// <summary>Stock out. Refuses to go below zero.</summary>
    Task IssueAsync(StockEntryInput input, CancellationToken ct = default);
    /// <summary>Stock take: sets the quantity to the counted value and records the difference.</summary>
    Task AdjustAsync(int materialId, decimal countedQuantity, string? note, CancellationToken ct = default);

    Task<IReadOnlyList<StockMovementRow>> GetMovementsAsync(int materialId, int take = 200, CancellationToken ct = default);
    Task<InventorySummary> GetSummaryAsync(CancellationToken ct = default);
}

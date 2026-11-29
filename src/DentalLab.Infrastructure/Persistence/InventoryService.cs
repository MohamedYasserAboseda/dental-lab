using DentalLab.Application.Abstractions;
using DentalLab.Application.Inventory;
using DentalLab.Domain;
using DentalLab.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

public sealed class InventoryService(
    IDbContextFactory<DentalLabDbContext> factory,
    IValidator<InventoryItemInput> itemValidator,
    IValidator<StockEntryInput> stockValidator) : IInventoryService
{
    public async Task<IReadOnlyList<InventoryItemRow>> SearchAsync(string? term, bool lowStockOnly, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        IQueryable<Material> query = db.Materials.AsNoTracking();

        var text = term?.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            var like = $"%{EscapeLike(text)}%";
            query = query.Where(m => EF.Functions.Like(m.Name, like, "\\") ||
                                     (m.NameAr != null && EF.Functions.Like(m.NameAr, like, "\\")));
        }

        var rows = await query.OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new
            {
                m.Id, m.Name, m.NameAr, m.Unit, m.QuantityOnHand, m.ReorderLevel, m.AverageCost,
                m.IsActive, m.SupplierId, SupplierName = m.Supplier!.Name
            })
            .ToListAsync(ct);

        var items = rows.Select(r => new InventoryItemRow(
            r.Id, r.Name, r.NameAr, r.Unit, r.QuantityOnHand, r.ReorderLevel, r.AverageCost,
            Money.Round(r.QuantityOnHand * r.AverageCost), r.SupplierId, r.SupplierName, r.IsActive,
            r.ReorderLevel > 0 && r.QuantityOnHand <= r.ReorderLevel)).ToList();

        return lowStockOnly ? items.Where(i => i.IsLowStock).ToList() : items;
    }

    public async Task<InventoryItemRow?> GetAsync(int materialId, CancellationToken ct = default)
    {
        var items = await SearchAsync(null, lowStockOnly: false, ct);
        return items.FirstOrDefault(i => i.Id == materialId);
    }

    public async Task<int> CreateItemAsync(InventoryItemInput input, CancellationToken ct = default)
    {
        await itemValidator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);

        var name = input.Name.Trim().ToLower();
        if (await db.Materials.AnyAsync(m => m.Name.ToLower() == name, ct)) throw Fail("Name", "DuplicateName");
        if (input.SupplierId is int supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            throw Fail("SupplierId", "SupplierNotFound");

        var next = (await db.Materials.Select(m => (int?)m.SortOrder).MaxAsync(ct) ?? -1) + 1;
        var material = Material.Create(input.Name, input.NameAr, input.IsActive, next);
        material.SetStockSettings(input.Unit, input.ReorderLevel, input.SupplierId);
        db.Materials.Add(material);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(AuditLog.Create("InventoryItemCreated", nameof(Material), material.Id.ToString(), $"Reorder={material.ReorderLevel}"));
        await db.SaveChangesAsync(ct);
        return material.Id;
    }

    public async Task UpdateItemAsync(int materialId, InventoryItemInput input, CancellationToken ct = default)
    {
        await itemValidator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);

        var material = await db.Materials.FirstOrDefaultAsync(m => m.Id == materialId, ct)
            ?? throw Fail("MaterialId", "MaterialNotFound");
        var name = input.Name.Trim().ToLower();
        if (await db.Materials.AnyAsync(m => m.Id != materialId && m.Name.ToLower() == name, ct)) throw Fail("Name", "DuplicateName");
        if (input.SupplierId is int supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            throw Fail("SupplierId", "SupplierNotFound");

        material.Update(input.Name, input.NameAr, input.IsActive);
        material.SetStockSettings(input.Unit, input.ReorderLevel, input.SupplierId);
        db.AuditLogs.Add(AuditLog.Create("InventoryItemUpdated", nameof(Material), materialId.ToString()));
        await db.SaveChangesAsync(ct);
    }

    public async Task ReceiveAsync(StockEntryInput input, CancellationToken ct = default)
    {
        await stockValidator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var material = await db.Materials.FirstOrDefaultAsync(m => m.Id == input.MaterialId, ct)
            ?? throw Fail("MaterialId", "MaterialNotFound");

        material.Receive(input.Quantity, input.UnitCost);
        db.StockMovements.Add(StockMovement.Create(material.Id, StockMovementKind.Receipt, input.Quantity,
            input.UnitCost, material.QuantityOnHand, input.Date, input.Note));
        db.AuditLogs.Add(AuditLog.Create("StockReceived", nameof(Material), material.Id.ToString(),
            $"Qty={Money.Round(input.Quantity)} Cost={Money.Round(input.UnitCost)}"));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task IssueAsync(StockEntryInput input, CancellationToken ct = default)
    {
        await stockValidator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var material = await db.Materials.FirstOrDefaultAsync(m => m.Id == input.MaterialId, ct)
            ?? throw Fail("MaterialId", "MaterialNotFound");
        if (Money.Round(input.Quantity) > material.QuantityOnHand) throw Fail("Quantity", "InsufficientStock");

        material.Issue(input.Quantity);
        db.StockMovements.Add(StockMovement.Create(material.Id, StockMovementKind.Issue, input.Quantity,
            material.AverageCost, material.QuantityOnHand, input.Date, input.Note));
        db.AuditLogs.Add(AuditLog.Create("StockIssued", nameof(Material), material.Id.ToString(),
            $"Qty={Money.Round(input.Quantity)}"));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AdjustAsync(int materialId, decimal countedQuantity, string? note, CancellationToken ct = default)
    {
        countedQuantity = Money.Round(countedQuantity);
        if (countedQuantity < 0) throw Fail("Quantity", "QuantityRange");

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var material = await db.Materials.FirstOrDefaultAsync(m => m.Id == materialId, ct)
            ?? throw Fail("MaterialId", "MaterialNotFound");
        var difference = Money.Round(countedQuantity - material.QuantityOnHand);
        if (difference == 0) throw Fail("Quantity", "NoStockChange");

        material.AdjustTo(countedQuantity);
        db.StockMovements.Add(StockMovement.Create(material.Id, StockMovementKind.Adjustment, Math.Abs(difference),
            material.AverageCost, material.QuantityOnHand, DateTime.Today, note));
        db.AuditLogs.Add(AuditLog.Create("StockAdjusted", nameof(Material), material.Id.ToString(),
            $"From={Money.Round(countedQuantity - difference)} To={countedQuantity}"));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<StockMovementRow>> GetMovementsAsync(int materialId, int take = 200, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.StockMovements.AsNoTracking().Where(m => m.MaterialId == materialId)
            .OrderByDescending(m => m.DateUtc).ThenByDescending(m => m.Id)
            .Take(Math.Clamp(take, 1, 1000))
            .Select(m => new StockMovementRow(m.Id, m.DateUtc, m.Kind, m.Quantity, m.UnitCost, m.BalanceAfter, m.Note))
            .ToListAsync(ct);
        return rows;
    }

    public async Task DeleteItemAsync(int materialId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var material = await db.Materials.FirstOrDefaultAsync(m => m.Id == materialId, ct)
            ?? throw Fail("MaterialId", "MaterialNotFound");

        var hasHistory = await db.StockMovements.AnyAsync(s => s.MaterialId == materialId, ct)
            || await db.Cases.AnyAsync(c => c.MaterialId == materialId, ct);
        if (hasHistory) throw Fail("MaterialId", "MaterialHasHistory");

        db.Materials.Remove(material);
        db.AuditLogs.Add(AuditLog.Create("InventoryItemDeleted", nameof(Material), materialId.ToString(), $"Name={material.Name}"));
        await db.SaveChangesAsync(ct);
    }

    public async Task<InventorySummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var items = await SearchAsync(null, lowStockOnly: false, ct);
        return new InventorySummary(items.Count, items.Count(i => i.IsLowStock), Money.Round(items.Sum(i => i.StockValue)));
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static ValidationException Fail(string property, string code)
        => new([new ValidationFailure(property, code) { ErrorCode = code }]);
}

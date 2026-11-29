using DentalLab.Domain.Entities;
using FluentValidation;

namespace DentalLab.Application.Inventory;

public sealed record InventoryItemRow(
    int Id, string Name, string? NameAr, string? Unit, decimal QuantityOnHand, decimal ReorderLevel,
    decimal AverageCost, decimal StockValue, int? SupplierId, string? SupplierName, bool IsActive, bool IsLowStock)
{
    public string Display(bool arabic) => arabic && !string.IsNullOrWhiteSpace(NameAr) ? NameAr! : Name;
}

public sealed record InventoryItemInput(string Name, string? NameAr, string? Unit, decimal ReorderLevel, int? SupplierId, bool IsActive);

/// <summary>A receipt (stock in) or an issue (stock out) of one material.</summary>
public sealed record StockEntryInput(int MaterialId, decimal Quantity, decimal UnitCost, DateTime Date, string? Note);

public sealed record StockMovementRow(
    int Id, DateTime DateUtc, StockMovementKind Kind, decimal Quantity, decimal UnitCost, decimal BalanceAfter, string? Note);

public sealed record InventorySummary(int ItemCount, int LowStockCount, decimal TotalValue);

public sealed class InventoryItemInputValidator : AbstractValidator<InventoryItemInput>
{
    public InventoryItemInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithErrorCode("NameRequired");
        RuleFor(x => x.Name).MaximumLength(100).WithErrorCode("NameTooLong");
        RuleFor(x => x.NameAr!).MaximumLength(100).WithErrorCode("NameTooLong").When(x => x.NameAr is not null);
        RuleFor(x => x.Unit!).MaximumLength(20).WithErrorCode("UnitTooLong").When(x => x.Unit is not null);
        RuleFor(x => x.ReorderLevel).InclusiveBetween(0m, 1_000_000m).WithErrorCode("ReorderRange");
    }
}

public sealed class StockEntryInputValidator : AbstractValidator<StockEntryInput>
{
    public StockEntryInputValidator()
    {
        RuleFor(x => x.MaterialId).GreaterThan(0).WithErrorCode("MaterialRequired");
        RuleFor(x => x.Quantity).InclusiveBetween(0.01m, 1_000_000m).WithErrorCode("StockQuantity");
        RuleFor(x => x.UnitCost).InclusiveBetween(0m, 10_000_000m).WithErrorCode("UnitCostRange");
        RuleFor(x => x.Date).NotEmpty().WithErrorCode("DateRequired");
        RuleFor(x => x.Note!).MaximumLength(300).WithErrorCode("NotesTooLong").When(x => x.Note is not null);
    }
}

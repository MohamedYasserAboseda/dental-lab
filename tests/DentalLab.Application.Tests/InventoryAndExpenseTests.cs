using DentalLab.Application.Expenses;
using DentalLab.Application.Inventory;
using DentalLab.Application.Suppliers;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>Inventory, suppliers and expenses against a real in-memory SQLite database.</summary>
public sealed class InventoryAndExpenseTests : IDisposable
{
    private sealed class Factory(DbContextOptions<DentalLabDbContext> o) : IDbContextFactory<DentalLabDbContext>
    {
        public DentalLabDbContext CreateDbContext() => new(o);
    }

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly Factory _factory;
    private readonly InventoryService _inventory;
    private readonly SupplierService _suppliers;
    private readonly ExpenseService _expenses;

    public InventoryAndExpenseTests()
    {
        _conn.Open();
        var options = new DbContextOptionsBuilder<DentalLabDbContext>().UseSqlite(_conn).Options;
        _factory = new Factory(options);
        using (var db = _factory.CreateDbContext()) db.Database.EnsureCreated();
        _inventory = new InventoryService(_factory, new InventoryItemInputValidator(), new StockEntryInputValidator());
        _suppliers = new SupplierService(_factory, new SupplierInputValidator());
        _expenses = new ExpenseService(_factory, new ExpenseInputValidator());
    }

    public void Dispose() => _conn.Dispose();

    private static InventoryItemInput Item(string name, string? unit = "g", decimal reorder = 0, int? supplierId = null)
        => new(name, null, unit, reorder, supplierId, true);

    private static StockEntryInput Stock(int id, decimal qty, decimal cost = 0, string? note = null)
        => new(id, qty, cost, DateTime.Today, note);

    [Fact]
    public async Task Receive_Twice_KeepsMovingAverageCost()
    {
        var id = await _inventory.CreateItemAsync(Item("Zirconia block"));
        await _inventory.ReceiveAsync(Stock(id, 10, 10));
        await _inventory.ReceiveAsync(Stock(id, 10, 20));

        var row = await _inventory.GetAsync(id);
        Assert.NotNull(row);
        Assert.Equal(20m, row!.QuantityOnHand);
        Assert.Equal(15m, row.AverageCost);
        Assert.Equal(300m, row.StockValue);
    }

    [Fact]
    public async Task Receive_WritesMovementWithBalanceAfter()
    {
        var id = await _inventory.CreateItemAsync(Item("Plaster"));
        await _inventory.ReceiveAsync(Stock(id, 5, 3));
        await _inventory.IssueAsync(Stock(id, 2));

        var moves = await _inventory.GetMovementsAsync(id);
        Assert.Equal(2, moves.Count);
        var latest = moves[0];
        Assert.Equal(StockMovementKind.Issue, latest.Kind);
        Assert.Equal(2m, latest.Quantity);
        Assert.Equal(3m, latest.BalanceAfter);
        Assert.Equal(5m, moves[1].BalanceAfter);
    }

    [Fact]
    public async Task Issue_BeyondStock_ThrowsInsufficientStock()
    {
        var id = await _inventory.CreateItemAsync(Item("Wax"));
        await _inventory.ReceiveAsync(Stock(id, 1, 5));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _inventory.IssueAsync(Stock(id, 2)));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "InsufficientStock");
        var row = await _inventory.GetAsync(id);
        Assert.Equal(1m, row!.QuantityOnHand);
    }

    [Fact]
    public async Task Adjust_SetsCountedQuantity_AndRefusesNoChange()
    {
        var id = await _inventory.CreateItemAsync(Item("Acrylic"));
        await _inventory.ReceiveAsync(Stock(id, 10, 2));

        await _inventory.AdjustAsync(id, 7, "stock take");
        var row = await _inventory.GetAsync(id);
        Assert.Equal(7m, row!.QuantityOnHand);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _inventory.AdjustAsync(id, 7, null));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "NoStockChange");
    }

    [Fact]
    public async Task Search_LowStockOnly_AndSummary()
    {
        var low = await _inventory.CreateItemAsync(Item("Burs", reorder: 5));
        var fine = await _inventory.CreateItemAsync(Item("Silicone", reorder: 5));
        await _inventory.ReceiveAsync(Stock(low, 2, 10));
        await _inventory.ReceiveAsync(Stock(fine, 20, 4));

        var lowOnly = await _inventory.SearchAsync(null, lowStockOnly: true);
        var single = Assert.Single(lowOnly);
        Assert.Equal(low, single.Id);

        var summary = await _inventory.GetSummaryAsync();
        Assert.Equal(2, summary.ItemCount);
        Assert.Equal(1, summary.LowStockCount);
        Assert.Equal(100m, summary.TotalValue);
    }

    [Fact]
    public async Task CreateItem_DuplicateName_Throws()
    {
        await _inventory.CreateItemAsync(Item("Cement"));
        var ex = await Assert.ThrowsAsync<ValidationException>(() => _inventory.CreateItemAsync(Item("cement")));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "DuplicateName");
    }

    [Fact]
    public async Task Receive_ZeroQuantity_Throws()
    {
        var id = await _inventory.CreateItemAsync(Item("Gloves"));
        await Assert.ThrowsAsync<ValidationException>(() => _inventory.ReceiveAsync(Stock(id, 0, 1)));
    }

    [Fact]
    public async Task Supplier_CreateLookupAndDuplicate()
    {
        var id = await _suppliers.CreateAsync(new SupplierInput("Cairo Dental Supply", "القاهرة", "0100", null, true));
        var lookup = await _suppliers.LookupAsync(activeOnly: true);
        var only = Assert.Single(lookup);
        Assert.Equal(id, only.Id);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _suppliers.CreateAsync(new SupplierInput("cairo dental supply", null, null, null, true)));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "DuplicateName");
    }

    [Fact]
    public async Task Item_CanBeLinkedToSupplier()
    {
        var supplierId = await _suppliers.CreateAsync(new SupplierInput("Nile Materials", null, null, null, true));
        var id = await _inventory.CreateItemAsync(Item("Alloy", supplierId: supplierId));

        var row = await _inventory.GetAsync(id);
        Assert.Equal(supplierId, row!.SupplierId);
        Assert.Equal("Nile Materials", row.SupplierName);
    }

    [Fact]
    public async Task Expense_NumbersSequentially_AndTotalsByCategory()
    {
        var first = await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Materials, 250m,
            PaymentMethod.Cash, null, "Zirconia", null));
        var second = await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Materials, 100m,
            PaymentMethod.Cash, null, "Plaster", null));
        var third = await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Rent, 500m,
            PaymentMethod.BankTransfer, null, "Workshop rent", null));

        var rows = await _expenses.SearchAsync(new ExpenseQuery(null, null, DateTime.Today, DateTime.Today, 1, 50));
        Assert.Equal(3, rows.TotalCount);
        var numbers = rows.Items.Select(r => r.Number).OrderBy(n => n).ToList();
        Assert.Equal(3, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.StartsWith($"EXP-{DateTime.Now.Year}-", n));

        var summary = await _expenses.GetSummaryAsync(DateTime.Today, DateTime.Today);
        Assert.Equal(850m, summary.Total);
        Assert.Equal(3, summary.Count);
        Assert.Equal(2, summary.ByCategory.Count);
        Assert.Equal(350m, summary.ByCategory.First(c => c.Category == ExpenseCategory.Materials).Amount);

        var materialsOnly = await _expenses.SearchAsync(new ExpenseQuery(null, ExpenseCategory.Materials,
            DateTime.Today, DateTime.Today, 1, 50));
        Assert.Equal(2, materialsOnly.TotalCount);

        var updated = await _expenses.GetAsync(third);
        Assert.Equal("Workshop rent", updated!.Description);
        Assert.Equal(first, rows.Items.First(r => r.Number.EndsWith("000001")).Id);
        Assert.Equal(second + 1, third);
    }

    [Fact]
    public async Task Expense_SearchIgnoresOtherDates()
    {
        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today.AddMonths(-2), ExpenseCategory.Utilities, 60m,
            PaymentMethod.Cash, null, "Electricity", null));
        var inRange = await _expenses.SearchAsync(new ExpenseQuery(null, null, DateTime.Today.AddDays(-1), DateTime.Today, 1, 50));
        Assert.Equal(0, inRange.TotalCount);

        var all = await _expenses.SearchAsync(new ExpenseQuery(null, null, DateTime.Today.AddMonths(-3), DateTime.Today, 1, 50));
        Assert.Equal(1, all.TotalCount);
    }

    [Fact]
    public async Task Expense_Delete_RemovesIt()
    {
        var id = await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Other, 15m,
            PaymentMethod.Cash, null, "Tea", null));
        await _expenses.DeleteAsync(id);

        Assert.Null(await _expenses.GetAsync(id));
        var ex = await Assert.ThrowsAsync<ValidationException>(() => _expenses.DeleteAsync(id));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "ExpenseNotFound");
    }

    [Fact]
    public async Task Expense_ZeroAmount_Throws()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _expenses.CreateAsync(new ExpenseInput(DateTime.Today,
            ExpenseCategory.Materials, 0m, PaymentMethod.Cash, null, "Nothing", null)));
    }

    [Fact]
    public async Task Expense_UnknownSupplier_Throws()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() => _expenses.CreateAsync(new ExpenseInput(
            DateTime.Today, ExpenseCategory.Materials, 10m, PaymentMethod.Cash, 999, "Gloves", null)));
        Assert.Contains(ex.Errors, e => e.ErrorCode == "SupplierNotFound");
    }
}

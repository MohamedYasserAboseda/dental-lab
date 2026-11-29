using DentalLab.Application.Abstractions;
using DentalLab.Application.Billing;
using DentalLab.Application.Cases;
using DentalLab.Application.Catalog;
using DentalLab.Application.Doctors;
using DentalLab.Application.Expenses;
using DentalLab.Application.Inventory;
using DentalLab.Application.Patients;
using DentalLab.Application.Suppliers;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>The Settings "clear test data" wipe: everything operational goes, catalog and settings stay.</summary>
public sealed class MaintenanceServiceTests : IDisposable
{
    private sealed class Factory(DbContextOptions<DentalLabDbContext> o) : IDbContextFactory<DentalLabDbContext>
    {
        public DentalLabDbContext CreateDbContext() => new(o);
    }

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly Factory _factory;
    private readonly MaintenanceService _maintenance;
    private readonly DoctorService _doctors;
    private readonly PatientService _patients;
    private readonly CatalogService _catalog;
    private readonly CaseService _cases;
    private readonly InventoryService _inventory;
    private readonly SupplierService _suppliers;
    private readonly ExpenseService _expenses;
    private readonly BillingService _billing;

    public MaintenanceServiceTests()
    {
        _conn.Open();
        _factory = new Factory(new DbContextOptionsBuilder<DentalLabDbContext>().UseSqlite(_conn).Options);
        using (var db = _factory.CreateDbContext())
        {
            db.Database.EnsureCreated();
            CatalogSeeder.SeedAsync(db).GetAwaiter().GetResult();
            db.RestorationTypes.Add(RestorationType.Create("Zirconia", "زيركون", 0m, true, 0));
            db.SaveChanges();
        }
        _maintenance = new MaintenanceService(_factory);
        _doctors = new DoctorService(_factory, new DoctorInputValidator());
        _patients = new PatientService(_factory, new PatientInputValidator());
        _catalog = new CatalogService(_factory, new CatalogItemInputValidator());
        _cases = new CaseService(_factory, new CaseInputValidator());
        _inventory = new InventoryService(_factory, new InventoryItemInputValidator(), new StockEntryInputValidator());
        _suppliers = new SupplierService(_factory, new SupplierInputValidator());
        _expenses = new ExpenseService(_factory, new ExpenseInputValidator());
        _billing = new BillingService(_factory, new InvoiceInputValidator(), new PaymentInputValidator(), new AdjustmentInputValidator());
    }

    public void Dispose() => _conn.Dispose();

    private async Task FillWithTestDataAsync()
    {
        var doctor = await _doctors.CreateAsync(new DoctorInput("Dr A", null, null, null, null, null, 100m, true));
        var patient = await _patients.CreateAsync(new PatientInput("P1", doctor, null, null));
        var type = (await _catalog.GetRestorationTypesAsync(true)).First().Id;
        var caseId = await _cases.CreateAsync(new CaseInput(doctor, patient, type, null, "A2", 1, 100, 0,
            DateTime.Today.AddDays(5), null, [11]));
        var invoice = await _billing.CreateInvoiceAsync(new InvoiceInput(doctor, [caseId], 0m, null));
        await _billing.RecordPaymentAsync(new PaymentInput(doctor, invoice, DateTime.Today, 50m, PaymentMethod.Cash, null));
        var supplier = await _suppliers.CreateAsync(new SupplierInput("Sup A", null, null, null, true));
        var item = await _inventory.CreateItemAsync(new InventoryItemInput("Test item", null, "pcs", 0, supplier, true));
        await _inventory.ReceiveAsync(new StockEntryInput(item, 5, 10, DateTime.Today, null));
        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Materials, 200m, PaymentMethod.Cash,
            supplier, "materials", null));
    }

    private async Task<Counts> ReadCountsAsync()
    {
        using var db = _factory.CreateDbContext();
        return new Counts(
            await db.Doctors.CountAsync(), await db.Patients.CountAsync(), await db.Cases.CountAsync(),
            await db.CaseTeeth.CountAsync(), await db.Invoices.CountAsync(), await db.InvoiceLines.CountAsync(),
            await db.Payments.CountAsync(), await db.LedgerEntries.CountAsync(), await db.StockMovements.CountAsync(),
            await db.Expenses.CountAsync(), await db.Suppliers.CountAsync(), await db.Materials.CountAsync(),
            await db.RestorationTypes.CountAsync());
    }

    private sealed record Counts(int Doctors, int Patients, int Cases, int Teeth, int Invoices, int Lines,
        int Payments, int Ledger, int Movements, int Expenses, int Suppliers, int Materials, int Types);

    [Fact]
    public async Task Clear_WipesAllOperationalData()
    {
        await FillWithTestDataAsync();
        var before = await ReadCountsAsync();
        Assert.True(before is { Doctors: 1, Patients: 1, Cases: 1, Invoices: 1, Payments: 1, Expenses: 1, Suppliers: 1 });
        Assert.True(before.Ledger > 0 && before.Movements > 0);

        await _maintenance.ClearTestDataAsync();

        var after = await ReadCountsAsync();
        Assert.Equal(0, after.Doctors);
        Assert.Equal(0, after.Patients);
        Assert.Equal(0, after.Cases);
        Assert.Equal(0, after.Teeth);
        Assert.Equal(0, after.Invoices);
        Assert.Equal(0, after.Lines);
        Assert.Equal(0, after.Payments);
        Assert.Equal(0, after.Ledger);
        Assert.Equal(0, after.Movements);
        Assert.Equal(0, after.Expenses);
        Assert.Equal(0, after.Suppliers);
        Assert.Equal(0, after.Types); // the wipe also clears restoration types: only inventory ships pre-filled
    }

    [Fact]
    public async Task Clear_ReseedsDefaultMaterialsAtZeroStock()
    {
        await FillWithTestDataAsync();

        await _maintenance.ClearTestDataAsync();

        var materials = await _inventory.SearchAsync(null, lowStockOnly: false);
        Assert.Equal(28, materials.Count);
        Assert.All(materials, m => Assert.Equal(0m, m.QuantityOnHand));
        Assert.All(materials, m => Assert.Null(m.SupplierId));
        Assert.Contains(materials, m => m.Name.Contains("Vita"));
    }

    [Fact]
    public async Task Clear_KeepsSettingsAndWritesAuditEntry()
    {
        using (var db = _factory.CreateDbContext())
        {
            db.Settings.Add(new AppSetting { Key = "LabName", Value = "My Lab" });
            await db.SaveChangesAsync();
        }
        await FillWithTestDataAsync();

        await _maintenance.ClearTestDataAsync();

        using var after = _factory.CreateDbContext();
        Assert.Equal("My Lab", (await after.Settings.SingleAsync(s => s.Key == "LabName")).Value);
        Assert.True(await after.AuditLogs.AnyAsync(a => a.Action == "TestDataCleared"));
    }

    [Fact]
    public async Task Clear_OnEmptyDatabaseKeepsDefaults()
    {
        await _maintenance.ClearTestDataAsync();
        await _maintenance.ClearTestDataAsync();

        var counts = await ReadCountsAsync();
        Assert.Equal(28, counts.Materials);
        Assert.Equal(0, counts.Types);
    }
}

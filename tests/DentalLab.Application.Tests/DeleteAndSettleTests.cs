using DentalLab.Application.Abstractions;
using DentalLab.Application.Billing;
using DentalLab.Application.Cases;
using DentalLab.Application.Catalog;
using DentalLab.Application.Doctors;
using DentalLab.Application.Inventory;
using DentalLab.Application.Patients;
using DentalLab.Application.Suppliers;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>Delete-with-history-guard for doctors, patients, inventory items and suppliers, plus one-tap account settle.</summary>
public sealed class DeleteAndSettleTests : IDisposable
{
    private sealed class Factory(DbContextOptions<DentalLabDbContext> o) : IDbContextFactory<DentalLabDbContext>
    {
        public DentalLabDbContext CreateDbContext() => new(o);
    }

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly Factory _factory;
    private readonly DoctorService _doctors;
    private readonly PatientService _patients;
    private readonly CatalogService _catalog;
    private readonly CaseService _cases;
    private readonly InventoryService _inventory;
    private readonly SupplierService _suppliers;
    private readonly BillingService _billing;

    public DeleteAndSettleTests()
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
        _doctors = new DoctorService(_factory, new DoctorInputValidator());
        _patients = new PatientService(_factory, new PatientInputValidator());
        _catalog = new CatalogService(_factory, new CatalogItemInputValidator());
        _cases = new CaseService(_factory, new CaseInputValidator());
        _inventory = new InventoryService(_factory, new InventoryItemInputValidator(), new StockEntryInputValidator());
        _suppliers = new SupplierService(_factory, new SupplierInputValidator());
        _billing = new BillingService(_factory, new InvoiceInputValidator(), new PaymentInputValidator(), new AdjustmentInputValidator());
    }

    public void Dispose() => _conn.Dispose();

    private async Task<int> NewDoctorAsync(string name = "Dr A", decimal opening = 0m)
        => await _doctors.CreateAsync(new DoctorInput(name, null, null, null, null, null, opening, true));

    private async Task<int> NewPatientAsync(int doctorId, string name = "P1")
        => await _patients.CreateAsync(new PatientInput(name, doctorId, null, null));

    private async Task<int> NewCaseAsync(int doctorId, int patientId, int? materialId = null)
    {
        var type = (await _catalog.GetRestorationTypesAsync(true)).First().Id;
        var input = new CaseInput(doctorId, patientId, type, materialId, "A2", 1, 100, 0,
            DateTime.Today.AddDays(5), null, [11]);
        return await _cases.CreateAsync(input);
    }

    [Fact]
    public async Task Doctor_Delete_RemovesDoctorWithoutHistory()
    {
        var id = await NewDoctorAsync();
        await _doctors.DeleteAsync(id);
        Assert.Null(await _doctors.GetAsync(id));
    }

    [Fact]
    public async Task Doctor_Delete_BlockedByOpeningBalanceLedgerEntry()
    {
        var id = await NewDoctorAsync(opening: 100m);
        await Assert.ThrowsAsync<ValidationException>(() => _doctors.DeleteAsync(id));
        Assert.NotNull(await _doctors.GetAsync(id));
    }

    [Fact]
    public async Task Doctor_Delete_BlockedByCase()
    {
        var d = await NewDoctorAsync();
        var p = await NewPatientAsync(d);
        await NewCaseAsync(d, p);
        await Assert.ThrowsAsync<ValidationException>(() => _doctors.DeleteAsync(d));
        Assert.NotNull(await _doctors.GetAsync(d));
    }

    [Fact]
    public async Task Patient_Delete_RemovesPatientWithoutCases()
    {
        var d = await NewDoctorAsync();
        var p = await NewPatientAsync(d);
        await _patients.DeleteAsync(p);
        Assert.Null(await _patients.GetAsync(p));
    }

    [Fact]
    public async Task Patient_Delete_BlockedByCase()
    {
        var d = await NewDoctorAsync();
        var p = await NewPatientAsync(d);
        await NewCaseAsync(d, p);
        await Assert.ThrowsAsync<ValidationException>(() => _patients.DeleteAsync(p));
        Assert.NotNull(await _patients.GetAsync(p));
    }

    [Fact]
    public async Task Inventory_Delete_RemovesItemWithoutMovements()
    {
        var id = await _inventory.CreateItemAsync(new InventoryItemInput("Temp item", null, "pcs", 0, null, true));
        await _inventory.DeleteItemAsync(id);
        Assert.Null(await _inventory.GetAsync(id));
    }

    [Fact]
    public async Task Inventory_Delete_BlockedByMovement()
    {
        var id = await _inventory.CreateItemAsync(new InventoryItemInput("Stocked item", null, "pcs", 0, null, true));
        await _inventory.ReceiveAsync(new StockEntryInput(id, 2, 10, DateTime.Today, null));
        await Assert.ThrowsAsync<ValidationException>(() => _inventory.DeleteItemAsync(id));
        Assert.NotNull(await _inventory.GetAsync(id));
    }

    [Fact]
    public async Task Inventory_Delete_BlockedByCaseUse()
    {
        var id = await _inventory.CreateItemAsync(new InventoryItemInput("Case material", null, "pcs", 0, null, true));
        var d = await NewDoctorAsync();
        var p = await NewPatientAsync(d);
        await NewCaseAsync(d, p, id);
        await Assert.ThrowsAsync<ValidationException>(() => _inventory.DeleteItemAsync(id));
        Assert.NotNull(await _inventory.GetAsync(id));
    }

    [Fact]
    public async Task Supplier_Delete_RemovesSupplierWithoutLinks()
    {
        var id = await _suppliers.CreateAsync(new SupplierInput("Sup A", null, null, null, true));
        await _suppliers.DeleteAsync(id);
        Assert.Null(await _suppliers.GetAsync(id));
    }

    [Fact]
    public async Task Supplier_Delete_BlockedByLinkedItem()
    {
        var sid = await _suppliers.CreateAsync(new SupplierInput("Sup B", null, null, null, true));
        await _inventory.CreateItemAsync(new InventoryItemInput("Linked item", null, "pcs", 0, sid, true));
        await Assert.ThrowsAsync<ValidationException>(() => _suppliers.DeleteAsync(sid));
        Assert.NotNull(await _suppliers.GetAsync(sid));
    }

    [Fact]
    public async Task Settle_AdjustmentOfNegativeBalanceClosesAccount()
    {
        var id = await NewDoctorAsync(opening: 250m);
        Assert.Equal(250m, (await _doctors.GetAsync(id))!.Balance);

        await _billing.AddAdjustmentAsync(new AdjustmentInput(id, -250m, "Account settlement"));

        Assert.Equal(0m, (await _doctors.GetAsync(id))!.Balance);
    }
}

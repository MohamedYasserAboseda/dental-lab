using DentalLab.Application.Billing;
using DentalLab.Application.Cases;
using DentalLab.Application.Catalog;
using DentalLab.Application.Doctors;
using DentalLab.Application.Expenses;
using DentalLab.Application.Inventory;
using DentalLab.Application.Patients;
using DentalLab.Application.Reports;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>The reports against a real in-memory SQLite database, built through the real services.</summary>
public sealed class ReportServiceTests : IDisposable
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
    private readonly BillingService _billing;
    private readonly InventoryService _inventory;
    private readonly ExpenseService _expenses;
    private readonly ReportService _reports;

    public ReportServiceTests()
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
        _billing = new BillingService(_factory, new InvoiceInputValidator(), new PaymentInputValidator(), new AdjustmentInputValidator());
        _inventory = new InventoryService(_factory, new InventoryItemInputValidator(), new StockEntryInputValidator());
        _expenses = new ExpenseService(_factory, new ExpenseInputValidator());
        _reports = new ReportService(_factory);
    }

    public void Dispose() => _conn.Dispose();

    private static ReportQuery Month => new(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today.AddDays(1));
    private static ReportQuery LastMonth
    {
        get
        {
            var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
            return new ReportQuery(start, start.AddMonths(1));
        }
    }

    private async Task<(int doctor, int patient, int type)> DoctorAsync(string name, decimal opening = 0)
    {
        var d = await _doctors.CreateAsync(new DoctorInput(name, null, null, null, null, null, opening, true));
        var p = await _patients.CreateAsync(new PatientInput("Pat " + name, d, null, null));
        var type = (await _catalog.GetRestorationTypesAsync(true)).First().Id;
        return (d, p, type);
    }

    private async Task<int> CaseAsync(int doctor, int patient, int type, decimal price)
    {
        var id = await _cases.CreateAsync(new CaseInput(doctor, patient, type, null, null, 1, price, 0m,
            DateTime.Today.AddDays(7), null, [11]));
        return id;
    }

    [Fact]
    public async Task EmptyDatabase_ReturnsZerosAndEmptyTables()
    {
        var r = await _reports.GetAsync(Month);

        Assert.Equal(0m, r.Billed);
        Assert.Equal(0m, r.Collected);
        Assert.Equal(0m, r.Expenses);
        Assert.Equal(0m, r.MaterialCost);
        Assert.Equal(0m, r.Profit);
        Assert.Equal(0, r.OpenInvoiceCount);
        Assert.Empty(r.Doctors);
        Assert.Empty(r.OpenInvoices);
        Assert.Empty(r.Materials);
        Assert.Empty(r.ExpenseCategories);
        Assert.Equal(Enum.GetValues<CaseStatus>().Length, r.Statuses.Count);
        Assert.Equal(4, r.Aging.Count);
        Assert.True(r.ProfitAvailable);
    }

    [Fact]
    public async Task Totals_ComeFromInvoicesPaymentsExpensesAndStockIssues()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var (b, pb, tb) = await DoctorAsync("Dr B");

        var caseA = await CaseAsync(a, pa, ta, 100m);
        var caseB = await CaseAsync(b, pb, tb, 200m);
        var invA = await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));
        await _billing.CreateInvoiceAsync(new InvoiceInput(b, [caseB], 0m, null));
        await _billing.RecordPaymentAsync(new PaymentInput(a, invA, DateTime.Today, 40m, PaymentMethod.Cash, null));

        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Rent, 50m, PaymentMethod.Cash, null, "Rent", null));

        var material = await _inventory.CreateItemAsync(new InventoryItemInput("Report Zirconia", null, "g", 2m, null, true));
        await _inventory.ReceiveAsync(new StockEntryInput(material, 10m, 5m, DateTime.Today, null));
        await _inventory.IssueAsync(new StockEntryInput(material, 4m, 0m, DateTime.Today, null));

        var r = await _reports.GetAsync(Month);

        Assert.Equal(300m, r.Billed);
        Assert.Equal(40m, r.Collected);
        Assert.Equal(50m, r.Expenses);
        Assert.Equal(20m, r.MaterialCost); // 4 units at the moving average cost of 5
        Assert.Equal(230m, r.Profit);      // 300 - 50 - 20
        Assert.Equal(2, r.InvoiceCount);
        Assert.Equal(1, r.PaymentCount);
        Assert.Equal(2, r.CaseCount);
        Assert.Equal(260m, r.Outstanding); // A: 100-40, B: 200
        Assert.Equal(2, r.OpenInvoiceCount);

        Assert.Equal(2, r.Doctors.Count);
        var drA = r.Doctors.Single(d => d.DoctorId == a);
        Assert.Equal(100m, drA.Billed);
        Assert.Equal(40m, drA.Collected);
        Assert.Equal(60m, drA.Balance);
        Assert.Equal(1, drA.Cases);

        var mat = r.Materials.Single(m => m.MaterialId == material);
        Assert.Equal(4m, mat.IssuedQuantity);
        Assert.Equal(20m, mat.IssuedCost);
        Assert.Equal(6m, mat.OnHand);
        Assert.Equal(30m, mat.StockValue);

        Assert.Equal(30m, r.Inventory.StockValue); // what is left after the issue
        Assert.Single(r.ExpenseCategories);
        Assert.Equal(ExpenseCategory.Rent, r.ExpenseCategories[0].Category);
    }

    [Fact]
    public async Task DoctorFilter_NarrowsRevenueAndTables_ButNotLabExpenses()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var (b, pb, tb) = await DoctorAsync("Dr B");
        var caseA = await CaseAsync(a, pa, ta, 100m);
        var caseB = await CaseAsync(b, pb, tb, 200m);
        await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));
        await _billing.CreateInvoiceAsync(new InvoiceInput(b, [caseB], 0m, null));
        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Rent, 50m, PaymentMethod.Cash, null, "Rent", null));

        var r = await _reports.GetAsync(new ReportQuery(Month.FromLocal, Month.ToExclusiveLocal, a));

        Assert.Equal(100m, r.Billed);
        Assert.Equal(1, r.CaseCount);
        Assert.Single(r.Doctors);
        Assert.Equal(a, r.Doctors[0].DoctorId);
        Assert.Single(r.OpenInvoices);
        Assert.Equal(50m, r.Expenses);      // expenses carry no doctor: always the whole lab
        Assert.False(r.ProfitAvailable);
        Assert.Equal(0m, r.Profit);
    }

    [Fact]
    public async Task Period_FiltersRevenue_ButUnpaidInvoicesStayVisible()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var caseA = await CaseAsync(a, pa, ta, 100m);
        await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));

        var r = await _reports.GetAsync(LastMonth);

        Assert.Equal(0m, r.Billed);
        Assert.DoesNotContain(r.Doctors, d => d.Billed != 0);
        Assert.Single(r.OpenInvoices);          // the money is still owed, whenever it was invoiced
        Assert.Equal(100m, r.Outstanding);
        Assert.Equal(100m, r.Aging.Sum(b => b.Amount));
    }

    [Fact]
    public async Task VoidedInvoices_AndReversedPayments_AreIgnored()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var caseA = await CaseAsync(a, pa, ta, 100m);
        var inv = await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));
        var payment = await _billing.RecordPaymentAsync(new PaymentInput(a, inv, DateTime.Today, 100m, PaymentMethod.Cash, null));
        await _billing.ReversePaymentAsync(payment, "mistake");
        await _billing.VoidInvoiceAsync(inv, "cancelled");

        var r = await _reports.GetAsync(Month);

        Assert.Equal(0m, r.Billed);
        Assert.Equal(0m, r.Collected);
        Assert.Equal(0, r.OpenInvoiceCount);
        Assert.Equal(0m, r.Outstanding);
    }

    [Fact]
    public async Task AgingBuckets_SplitTheUnpaidMoneyByAge()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var caseA = await CaseAsync(a, pa, ta, 100m);
        await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));

        var r = await _reports.GetAsync(Month);

        Assert.Equal(1, r.Aging.Single(b => b.Key == "Rep_Bucket_0_30").Count);
        Assert.Equal(100m, r.Aging.Single(b => b.Key == "Rep_Bucket_0_30").Amount);
        Assert.All(r.Aging.Where(b => b.Key != "Rep_Bucket_0_30"), b => Assert.Equal(0m, b.Amount));

        // every bucket key the screen and the PDF look up must exist in both languages
        var rm = new System.Resources.ResourceManager("DentalLab.Shared.Resources.Strings", typeof(DentalLab.Shared.AppPaths).Assembly);
        foreach (var bucket in r.Aging)
            foreach (var lang in new[] { "en", "ar" })
                Assert.False(string.IsNullOrWhiteSpace(rm.GetString(bucket.Key, new System.Globalization.CultureInfo(lang))), $"{bucket.Key} ({lang})");
    }

    [Fact]
    public async Task Series_UsesDaysForAShortPeriod_AndMonthsForAYear()
    {
        var (a, pa, ta) = await DoctorAsync("Dr A");
        var caseA = await CaseAsync(a, pa, ta, 100m);
        await _billing.CreateInvoiceAsync(new InvoiceInput(a, [caseA], 0m, null));

        var month = await _reports.GetAsync(Month);
        Assert.Equal(Month.ToExclusiveLocal.AddDays(-1).Day, month.Series.Count); // one bucket per day so far this month
        Assert.Equal(100m, month.Series.Sum(p => p.Billed));

        var year = await _reports.GetAsync(new ReportQuery(new DateTime(DateTime.Today.Year, 1, 1), DateTime.Today.AddDays(1)));
        Assert.Equal(DateTime.Today.Month, year.Series.Count); // one bucket per month so far this year
        Assert.Equal(100m, year.Series.Sum(p => p.Billed));
    }

    [Fact]
    public async Task LowStock_IsFlaggedInTheMaterialsTable()
    {
        var material = await _inventory.CreateItemAsync(new InventoryItemInput("Report Wax", null, "g", 5m, null, true));
        await _inventory.ReceiveAsync(new StockEntryInput(material, 2m, 3m, DateTime.Today, null));

        var r = await _reports.GetAsync(Month);

        Assert.True(r.Materials.Single().IsLowStock);
        Assert.Equal(1, r.Inventory.LowStockCount);
        Assert.Equal(6m, r.Inventory.StockValue);
    }
}

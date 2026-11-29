using System.Globalization;
using System.Text;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Billing;
using DentalLab.Application.Cases;
using DentalLab.Application.Catalog;
using DentalLab.Application.Doctors;
using DentalLab.Application.Documents;
using DentalLab.Application.Expenses;
using DentalLab.Application.Inventory;
using DentalLab.Application.Patients;
using DentalLab.Application.Reports;
using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Documents;
using DentalLab.Infrastructure.Persistence;
using DentalLab.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>The report as a printable PDF (real QuestPDF rendering) and as the Excel-friendly CSV.</summary>
public sealed class ReportDocumentTests : IDisposable
{
    private sealed class Factory(DbContextOptions<DentalLabDbContext> o) : IDbContextFactory<DentalLabDbContext>
    {
        public DentalLabDbContext CreateDbContext() => new(o);
    }
    private sealed class FixedLabs(LabSettings s) : ILabSettingsService
    {
        public Task<LabSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);
        public Task SaveAsync(LabSettings settings, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> SaveLogoAsync(string sourcePath, CancellationToken ct = default) => Task.FromResult(sourcePath);
    }

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dentallab-reports-" + Guid.NewGuid().ToString("N"));
    private readonly DoctorService _doctors;
    private readonly PatientService _patients;
    private readonly CatalogService _catalog;
    private readonly CaseService _cases;
    private readonly BillingService _billing;
    private readonly InventoryService _inventory;
    private readonly ExpenseService _expenses;
    private readonly ReportService _reports;
    private readonly PdfDocumentService _docs;

    public ReportDocumentTests()
    {
        _conn.Open();
        var factory = new Factory(new DbContextOptionsBuilder<DentalLabDbContext>().UseSqlite(_conn).Options);
        using (var db = factory.CreateDbContext()) { db.Database.EnsureCreated(); CatalogSeeder.SeedAsync(db).GetAwaiter().GetResult(); db.RestorationTypes.Add(RestorationType.Create("Zirconia", "زيركون", 0m, true, 0)); db.SaveChanges(); }

        _doctors = new DoctorService(factory, new DoctorInputValidator());
        _patients = new PatientService(factory, new PatientInputValidator());
        _catalog = new CatalogService(factory, new CatalogItemInputValidator());
        _cases = new CaseService(factory, new CaseInputValidator());
        _billing = new BillingService(factory, new InvoiceInputValidator(), new PaymentInputValidator(), new AdjustmentInputValidator());
        _inventory = new InventoryService(factory, new InventoryItemInputValidator(), new StockEntryInputValidator());
        _expenses = new ExpenseService(factory, new ExpenseInputValidator());
        _reports = new ReportService(factory);

        var labs = new FixedLabs(new LabSettings(new LabProfile("معمل الابتسامة Smile Lab", "القاهرة - مصر", "0100 000 0000", "lab@example.com", null, "EGP"),
            PrintFormat.A4, DocLanguageMode.FollowApp));
        _docs = new PdfDocumentService(_billing, _doctors, _cases, labs,
            new DocumentFolders(Path.Combine(_dir, "Invoices"), Path.Combine(_dir, "Receipts")), _reports);
    }

    public void Dispose()
    {
        _conn.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static ReportQuery ThisMonth
        => new(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today.AddDays(1));

    private async Task SeedAsync()
    {
        var d = await _doctors.CreateAsync(new DoctorInput("د. أحمد علي, استشاري", "عيادة الابتسامة", "0100 123 4567", null, "القاهرة", null, 0m, true));
        var p = await _patients.CreateAsync(new PatientInput("مريض تجريبي", d, null, null));
        var t = (await _catalog.GetRestorationTypesAsync(true)).First().Id;
        var c = await _cases.CreateAsync(new CaseInput(d, p, t, null, "A2", 2, 150m, 0m, DateTime.Today.AddDays(4), null, [11, 12]));
        var inv = await _billing.CreateInvoiceAsync(new InvoiceInput(d, [c], 0m, null));
        await _billing.RecordPaymentAsync(new PaymentInput(d, inv, DateTime.Today, 100m, PaymentMethod.Cash, null));

        var material = await _inventory.CreateItemAsync(new InventoryItemInput("Report Block", null, "g", 5m, null, true));
        await _inventory.ReceiveAsync(new StockEntryInput(material, 10m, 4m, DateTime.Today, null));
        await _inventory.IssueAsync(new StockEntryInput(material, 3m, 0m, DateTime.Today, null));

        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Rent, 75m, PaymentMethod.Cash, null, "إيجار", null));
        await _expenses.CreateAsync(new ExpenseInput(DateTime.Today, ExpenseCategory.Materials, 25m, PaymentMethod.Cash, null, "خامات", null));
    }

    [Theory]
    [InlineData(PrintFormat.A4, AppLanguage.Arabic)]
    [InlineData(PrintFormat.A5, AppLanguage.English)]
    public async Task Report_RendersAsPdf_InEveryFormatAndLanguage(PrintFormat format, AppLanguage language)
    {
        await SeedAsync();

        var doc = await _docs.CreateReportAsync(ThisMonth, new DocumentRequest(format, language));

        Assert.StartsWith("report-", doc.FileName);
        Assert.True(doc.Pdf.Length > 1500);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(doc.Pdf, 0, 5));
        Assert.NotEmpty(doc.Pages);
        Assert.All(doc.Pages, page => Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, page.Take(4).ToArray()));
    }

    [Fact]
    public async Task Report_RendersForADoctorFilterAndForAnEmptyPeriod()
    {
        await SeedAsync();
        var doctorId = (await _doctors.LookupAsync(false)).First().Id;

        var one = await _docs.CreateReportAsync(new ReportQuery(ThisMonth.FromLocal, ThisMonth.ToExclusiveLocal, doctorId),
            new DocumentRequest(PrintFormat.A4, AppLanguage.Arabic));
        Assert.True(one.Pdf.Length > 1500);

        var empty = await _docs.CreateReportAsync(new ReportQuery(new DateTime(2001, 1, 1), new DateTime(2001, 2, 1)),
            new DocumentRequest(PrintFormat.A4, AppLanguage.Arabic));
        Assert.True(empty.Pdf.Length > 1500);
    }

    [Fact]
    public async Task Csv_HasABomArabicLabelsAndEscapedCommas()
    {
        await SeedAsync();
        var data = await _reports.GetAsync(ThisMonth);

        var csv = ReportCsv.Build(data, "", AppLanguage.Arabic);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv.Take(3).ToArray());

        var text = Encoding.UTF8.GetString(csv, 3, csv.Length - 3);
        Assert.Contains("التقارير", text);
        Assert.Contains("أداء الأطباء", text);
        Assert.Contains("\"د. أحمد علي, استشاري\"", text);          // the comma inside the name is quoted
        Assert.Contains("300.00", text);                            // the invoiced total
        Assert.Contains("100.00", text);                            // the collected amount

        var enBytes = ReportCsv.Build(data, "", AppLanguage.English);
        var english = Encoding.UTF8.GetString(enBytes, 3, enBytes.Length - 3);
        Assert.Contains("Reports", english);
        Assert.DoesNotContain("التقارير", english);
    }

    [Fact]
    public async Task Csv_OmitsProfitWhenADoctorIsSelected()
    {
        await SeedAsync();
        var doctorId = (await _doctors.LookupAsync(false)).First().Id;
        var data = await _reports.GetAsync(new ReportQuery(ThisMonth.FromLocal, ThisMonth.ToExclusiveLocal, doctorId));

        var rm = new System.Resources.ResourceManager("DentalLab.Shared.Resources.Strings", typeof(AppPaths).Assembly);
        var profitLabel = rm.GetString("Rep_Card_Profit", new CultureInfo("en"))!;

        var bytes = ReportCsv.Build(data, "Dr", AppLanguage.English);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.DoesNotContain(profitLabel, text);
    }
}

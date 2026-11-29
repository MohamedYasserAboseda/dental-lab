using DentalLab.Application.Abstractions;
using DentalLab.Application.Reports;
using DentalLab.Domain;
using DentalLab.Domain.Entities;
using DentalLab.Domain.Services;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

/// <summary>
/// Builds the reports from the stored records. Decimal money is summed in memory: SQLite cannot SUM decimals.
/// Invoice and case dates are stored in UTC, so they are widened at the SQL level and then filtered on the
/// local calendar date, which is the date the user sees on screen.
/// </summary>
public sealed class ReportService(IDbContextFactory<DentalLabDbContext> factory) : IReportService
{
    private sealed record InvoiceFact(int Id, string Number, int DoctorId, string DoctorName, DateTime Date,
        decimal Total, decimal Paid, InvoiceStatus Status);
    private sealed record PaymentFact(int DoctorId, DateTime Date, decimal Amount);
    private sealed record ExpenseFact(ExpenseCategory Category, DateTime Date, decimal Amount);
    private sealed record CaseFact(int DoctorId, CaseStatus Status, decimal Total);
    private sealed record MovementFact(int MaterialId, decimal Quantity, decimal UnitCost);

    private static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    public async Task<ReportData> GetAsync(ReportQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var from = query.FromLocal.Date;
        var to = query.ToExclusiveLocal.Date;
        if (to <= from) to = from.AddDays(1);
        var doctorId = query.DoctorId is > 0 ? query.DoctorId : null;

        await using var db = await factory.CreateDbContextAsync(ct);

        // ---- invoices (one day of slack at each end, then an exact local-date filter)
        var invoiceFacts = (await db.Invoices.AsNoTracking()
                .Where(i => i.DateUtc >= from.AddDays(-1).ToUniversalTime() && i.DateUtc < to.AddDays(1).ToUniversalTime())
                .Select(i => new { i.Id, i.InvoiceNumber, i.DoctorId, DoctorName = i.Doctor!.FullName, i.DateUtc, i.Total, i.PaidAmount, i.Status })
                .ToListAsync(ct))
            .Select(i => new InvoiceFact(i.Id, i.InvoiceNumber, i.DoctorId, i.DoctorName, Local(i.DateUtc), i.Total, i.PaidAmount, i.Status))
            .Where(i => i.Status != InvoiceStatus.Voided && i.Date >= from && i.Date < to)
            .ToList();

        // ---- payments and expenses (both store plain local dates)
        var paymentFacts = (await db.Payments.AsNoTracking()
                .Where(p => !p.IsReversed && p.Date >= from && p.Date < to)
                .Select(p => new { p.DoctorId, p.Date, p.Amount })
                .ToListAsync(ct))
            .Select(p => new PaymentFact(p.DoctorId, p.Date, p.Amount)).ToList();

        var expenseFacts = (await db.Expenses.AsNoTracking()
                .Where(e => e.Date >= from && e.Date < to)
                .Select(e => new { e.Category, e.Date, e.Amount })
                .ToListAsync(ct))
            .Select(e => new ExpenseFact(e.Category, e.Date, e.Amount)).ToList();

        // ---- stock issued in the period = the material cost of the work done
        var movementFacts = (await db.StockMovements.AsNoTracking()
                .Where(m => m.Kind == StockMovementKind.Issue && m.DateUtc >= from && m.DateUtc < to)
                .Select(m => new { m.MaterialId, m.Quantity, m.UnitCost })
                .ToListAsync(ct))
            .Select(m => new MovementFact(m.MaterialId, m.Quantity, m.UnitCost)).ToList();

        // ---- cases received in the period
        var caseFacts = (await db.Cases.AsNoTracking()
                .Where(c => c.ReceivedUtc >= from.AddDays(-1).ToUniversalTime() && c.ReceivedUtc < to.AddDays(1).ToUniversalTime())
                .Select(c => new { c.DoctorId, c.Status, c.Total, c.ReceivedUtc })
                .ToListAsync(ct))
            .Select(c => new { Fact = new CaseFact(c.DoctorId, c.Status, c.Total), Date = Local(c.ReceivedUtc) })
            .Where(c => c.Date >= from && c.Date < to)
            .Select(c => c.Fact)
            .ToList();

        var doctors = (await db.Doctors.AsNoTracking().Select(d => new { d.Id, d.FullName }).ToListAsync(ct))
            .Select(d => (d.Id, d.FullName)).ToList();

        var balances = (await db.LedgerEntries.AsNoTracking().Select(l => new { l.DoctorId, l.Amount }).ToListAsync(ct))
            .GroupBy(l => l.DoctorId)
            .ToDictionary(g => g.Key, g => LedgerCalculator.Balance(g.Select(x => x.Amount)));

        var materials = (await db.Materials.AsNoTracking()
                .Select(m => new { m.Id, m.Name, m.Unit, m.QuantityOnHand, m.AverageCost, m.ReorderLevel })
                .ToListAsync(ct))
            .Select(m => new
            {
                m.Id, m.Name, m.Unit, m.QuantityOnHand, m.AverageCost, m.ReorderLevel,
                StockValue = Money.Round(m.QuantityOnHand * m.AverageCost),
                IsLowStock = m.ReorderLevel > 0 && m.QuantityOnHand <= m.ReorderLevel
            }).ToList();

        // ---- money totals
        bool ForDoctor(int id) => doctorId is null || doctorId == id;

        var billed = Money.Round(invoiceFacts.Where(i => ForDoctor(i.DoctorId)).Sum(i => i.Total));
        var collected = Money.Round(paymentFacts.Where(p => ForDoctor(p.DoctorId)).Sum(p => p.Amount));
        var expenses = Money.Round(expenseFacts.Sum(e => e.Amount));
        var materialCost = Money.Round(movementFacts.Sum(m => m.Quantity * m.UnitCost));
        var profit = doctorId is null ? Money.Round(billed - expenses - materialCost) : 0m;
        var outstanding = Money.Round(balances.Values.Where(b => b > 0).Sum());

        // ---- cases by stage
        var rangeCases = caseFacts.Where(c => ForDoctor(c.DoctorId)).ToList();
        var statuses = Enum.GetValues<CaseStatus>()
            .Select(s => new ReportStatusRow(s,
                rangeCases.Count(c => c.Status == s),
                Money.Round(rangeCases.Where(c => c.Status == s).Sum(c => c.Total))))
            .ToList();

        // ---- doctor performance (only doctors with activity in the period or a balance to show)
        var doctorRows = doctors
            .Where(d => doctorId is null || doctorId == d.Id)
            .Select(d => new ReportDoctorRow(d.Id, d.FullName,
                rangeCases.Count(c => c.DoctorId == d.Id),
                Money.Round(invoiceFacts.Where(i => i.DoctorId == d.Id).Sum(i => i.Total)),
                Money.Round(paymentFacts.Where(p => p.DoctorId == d.Id).Sum(p => p.Amount)),
                Money.Round(balances.GetValueOrDefault(d.Id))))
            .Where(r => r.Cases > 0 || r.Billed != 0 || r.Collected != 0 || r.Balance != 0)
            .OrderByDescending(r => r.Billed).ThenByDescending(r => r.Collected).ThenBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();

        // ---- unpaid invoices, with how long the money has been outstanding (no due-date policy is assumed)
        var today = DateTime.Today;
        var openInvoices = (await db.Invoices.AsNoTracking()
                .Where(i => i.Status != InvoiceStatus.Voided && i.Total > i.PaidAmount)
                .Select(i => new { i.Id, i.InvoiceNumber, i.DoctorId, DoctorName = i.Doctor!.FullName, i.DateUtc, i.Total, i.PaidAmount })
                .ToListAsync(ct))
            .Where(i => ForDoctor(i.DoctorId))
            .Select(i =>
            {
                var date = Local(i.DateUtc);
                var age = Math.Max(0, (today - date.Date).Days);
                return new ReportOpenInvoiceRow(i.Id, i.InvoiceNumber, i.DoctorName, date,
                    Money.Round(i.Total), Money.Round(i.PaidAmount), Money.Round(i.Total - i.PaidAmount), age);
            })
            .OrderByDescending(i => i.AgeDays).ThenBy(i => i.Number, StringComparer.Ordinal)
            .ToList();

        var aging = new List<ReportAgingBucket>
        {
            new("Rep_Bucket_0_30", openInvoices.Count(i => i.AgeDays <= 30), Money.Round(openInvoices.Where(i => i.AgeDays <= 30).Sum(i => i.Remaining))),
            new("Rep_Bucket_31_60", openInvoices.Count(i => i.AgeDays is > 30 and <= 60), Money.Round(openInvoices.Where(i => i.AgeDays is > 30 and <= 60).Sum(i => i.Remaining))),
            new("Rep_Bucket_61_90", openInvoices.Count(i => i.AgeDays is > 60 and <= 90), Money.Round(openInvoices.Where(i => i.AgeDays is > 60 and <= 90).Sum(i => i.Remaining))),
            new("Rep_Bucket_90", openInvoices.Count(i => i.AgeDays > 90), Money.Round(openInvoices.Where(i => i.AgeDays > 90).Sum(i => i.Remaining)))
        };

        // ---- materials: what was used in the period, and what is in stock now
        var usedByMaterial = movementFacts
            .GroupBy(m => m.MaterialId)
            .ToDictionary(g => g.Key, g => (Quantity: Money.Round(g.Sum(x => x.Quantity)), Cost: Money.Round(g.Sum(x => x.Quantity * x.UnitCost))));

        var materialRows = materials
            .Select(m =>
            {
                var used = usedByMaterial.GetValueOrDefault(m.Id);
                return new ReportMaterialRow(m.Id, m.Name, m.Unit, used.Quantity, used.Cost,
                    Money.Round(m.QuantityOnHand), m.StockValue, Money.Round(m.ReorderLevel), m.IsLowStock);
            })
            .Where(r => r.IssuedQuantity > 0 || r.OnHand > 0 || r.IsLowStock)
            .OrderByDescending(r => r.IsLowStock).ThenByDescending(r => r.IssuedCost).ThenBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();

        var inventory = new ReportInventorySummary(materials.Count, materials.Count(m => m.IsLowStock),
            Money.Round(materials.Sum(m => m.StockValue)));

        // ---- expenses by category
        var categories = expenseFacts
            .GroupBy(e => e.Category)
            .Select(g => new ReportExpenseCategoryRow(g.Key, g.Count(), Money.Round(g.Sum(e => e.Amount))))
            .OrderByDescending(c => c.Amount)
            .ToList();

        // ---- time series: days for a short period, months for a year or two, years beyond that
        var series = BuildSeries(from, to, doctorId is null ? null : doctorId, invoiceFacts, paymentFacts, expenseFacts);

        return new ReportData(from, to, doctorId, billed, collected, expenses, materialCost, profit,
            rangeCases.Count, invoiceFacts.Count(i => ForDoctor(i.DoctorId)), paymentFacts.Count(p => ForDoctor(p.DoctorId)),
            expenseFacts.Count, outstanding, openInvoices.Count,
            series, doctorRows, statuses, openInvoices, aging, materialRows, categories, inventory);
    }

    private static List<ReportSeriesPoint> BuildSeries(DateTime from, DateTime to, int? doctorId,
        IReadOnlyList<InvoiceFact> invoices, IReadOnlyList<PaymentFact> payments, IReadOnlyList<ExpenseFact> expenses)
    {
        var spanDays = (to - from).TotalDays;
        var points = new List<ReportSeriesPoint>();

        decimal Billed(DateTime s, DateTime e) => Money.Round(invoices
            .Where(i => (doctorId is null || i.DoctorId == doctorId) && i.Date >= s && i.Date < e).Sum(i => i.Total));
        decimal Collected(DateTime s, DateTime e) => Money.Round(payments
            .Where(p => (doctorId is null || p.DoctorId == doctorId) && p.Date >= s && p.Date < e).Sum(p => p.Amount));
        decimal Spent(DateTime s, DateTime e) => Money.Round(expenses
            .Where(x => x.Date >= s && x.Date < e).Sum(x => x.Amount));

        void Add(DateTime start, DateTime end)
            => points.Add(new ReportSeriesPoint(start, Billed(start, end), Collected(start, end), Spent(start, end)));

        if (spanDays <= 62)
        {
            for (var d = from; d < to; d = d.AddDays(1)) Add(d, d.AddDays(1));
        }
        else if (spanDays <= 731)
        {
            for (var m = new DateTime(from.Year, from.Month, 1); m < to; m = m.AddMonths(1))
            {
                var start = m < from ? from : m;
                var end = m.AddMonths(1) < to ? m.AddMonths(1) : to;
                Add(start, end);
            }
        }
        else
        {
            for (var y = new DateTime(from.Year, 1, 1); y < to; y = y.AddYears(1))
            {
                var start = y < from ? from : y;
                var end = y.AddYears(1) < to ? y.AddYears(1) : to;
                Add(start, end);
            }
        }

        return points;
    }
}

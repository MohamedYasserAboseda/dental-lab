using DentalLab.Domain.Entities;

namespace DentalLab.Application.Reports;

/// <summary>
/// One report request. Dates are LOCAL calendar dates: From is inclusive, ToExclusive is exclusive.
/// DoctorId null = the whole lab; a doctor id narrows the revenue, collections and cases to that doctor.
/// </summary>
public sealed record ReportQuery(DateTime FromLocal, DateTime ToExclusiveLocal, int? DoctorId = null)
{
    public bool IsWholeLab => DoctorId is null;
}

/// <summary>One point of the time series. Start is the first day of the bucket (a day, a month or a year).</summary>
public sealed record ReportSeriesPoint(DateTime Start, decimal Billed, decimal Collected, decimal Expenses);

public sealed record ReportDoctorRow(int DoctorId, string Name, int Cases, decimal Billed, decimal Collected, decimal Balance);

public sealed record ReportStatusRow(CaseStatus Status, int Count, decimal Value);

public sealed record ReportOpenInvoiceRow(
    int InvoiceId, string Number, string DoctorName, DateTime Date, decimal Total, decimal Paid, decimal Remaining, int AgeDays)
{
    public bool IsAged => AgeDays > 60;
}

/// <summary>How much of the unpaid money is how old. Key is a bucket name (Bucket_0_30 and so on).</summary>
public sealed record ReportAgingBucket(string Key, int Count, decimal Amount);

public sealed record ReportMaterialRow(
    int MaterialId, string Name, string? Unit, decimal IssuedQuantity, decimal IssuedCost,
    decimal OnHand, decimal StockValue, decimal ReorderLevel, bool IsLowStock);

public sealed record ReportExpenseCategoryRow(ExpenseCategory Category, int Count, decimal Amount);

public sealed record ReportInventorySummary(int ItemCount, int LowStockCount, decimal StockValue);

/// <summary>
/// Everything the reports screen and the report PDF need, computed in one pass.
/// Profit is only meaningful for the whole lab: expenses and material cost carry no doctor.
/// </summary>
public sealed record ReportData(
    DateTime FromLocal, DateTime ToExclusiveLocal, int? DoctorId,
    decimal Billed, decimal Collected, decimal Expenses, decimal MaterialCost, decimal Profit,
    int CaseCount, int InvoiceCount, int PaymentCount, int ExpenseCount,
    decimal Outstanding, int OpenInvoiceCount,
    IReadOnlyList<ReportSeriesPoint> Series,
    IReadOnlyList<ReportDoctorRow> Doctors,
    IReadOnlyList<ReportStatusRow> Statuses,
    IReadOnlyList<ReportOpenInvoiceRow> OpenInvoices,
    IReadOnlyList<ReportAgingBucket> Aging,
    IReadOnlyList<ReportMaterialRow> Materials,
    IReadOnlyList<ReportExpenseCategoryRow> ExpenseCategories,
    ReportInventorySummary Inventory)
{
    public bool ProfitAvailable => DoctorId is null;
}

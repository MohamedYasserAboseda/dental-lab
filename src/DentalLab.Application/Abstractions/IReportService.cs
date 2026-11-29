using DentalLab.Application.Reports;

namespace DentalLab.Application.Abstractions;

/// <summary>
/// Reports over the stored records. Every figure comes from real data:
/// billed = invoices issued in the period (voided excluded), collected = payments received (reversed excluded),
/// expenses = recorded expenses, material cost = stock issued in the period valued at its cost when issued.
/// </summary>
public interface IReportService
{
    Task<ReportData> GetAsync(ReportQuery query, CancellationToken ct = default);
}

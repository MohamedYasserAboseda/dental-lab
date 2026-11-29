using DentalLab.Application.Documents;
using DentalLab.Application.Reports;

namespace DentalLab.Application.Abstractions;

/// <summary>Builds the printable documents from the stored data. Invoices and receipts are also archived as PDF files.</summary>
public interface IDocumentService
{
    /// <summary>Used for both individual-case and consolidated invoices (the lines come from the invoice).</summary>
    Task<PrintableDocument> CreateInvoiceAsync(int invoiceId, DocumentRequest request, CancellationToken ct = default);
    Task<PrintableDocument> CreateReceiptAsync(int paymentId, DocumentRequest request, CancellationToken ct = default);
    Task<PrintableDocument> CreateStatementAsync(int doctorId, DocumentRequest request, CancellationToken ct = default);
    Task<PrintableDocument> CreateWorkOrderAsync(int caseId, DocumentRequest request, CancellationToken ct = default);

    /// <summary>The reports screen as a printable document: totals, doctors, unpaid invoices, materials, expenses, stages.</summary>
    Task<PrintableDocument> CreateReportAsync(ReportQuery query, DocumentRequest request, CancellationToken ct = default);
}

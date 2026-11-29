namespace DentalLab.Application.Abstractions;

public interface IMaintenanceService
{
    /// <summary>
    /// Wipes all operational data (cases, invoices, payments, ledger entries, doctors, patients, expenses,
    /// suppliers, stock movements, doctor prices, restoration types and the audit log), removes stored case files
    /// and generated documents, then re-seeds the default materials catalog at zero stock. Lab profile, branding
    /// and settings are kept. Callers must take a backup first.
    /// </summary>
    Task ClearTestDataAsync(CancellationToken ct = default);
}

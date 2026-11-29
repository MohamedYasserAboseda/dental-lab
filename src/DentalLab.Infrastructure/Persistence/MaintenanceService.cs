using DentalLab.Application.Abstractions;
using DentalLab.Domain.Entities;
using DentalLab.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

public sealed class MaintenanceService(IDbContextFactory<DentalLabDbContext> factory) : IMaintenanceService
{
    public async Task ClearTestDataAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Children before parents: every FK here is Restrict.
        await db.CaseAttachments.ExecuteDeleteAsync(ct);
        await db.CaseStatusHistory.ExecuteDeleteAsync(ct);
        await db.CaseTeeth.ExecuteDeleteAsync(ct);
        await db.Cases.ExecuteDeleteAsync(ct);
        await db.InvoiceLines.ExecuteDeleteAsync(ct);
        await db.Invoices.ExecuteDeleteAsync(ct);
        await db.Payments.ExecuteDeleteAsync(ct);
        await db.LedgerEntries.ExecuteDeleteAsync(ct);
        await db.StockMovements.ExecuteDeleteAsync(ct);
        await db.DoctorPrices.ExecuteDeleteAsync(ct);
        await db.RestorationTypes.ExecuteDeleteAsync(ct);
        await db.Expenses.ExecuteDeleteAsync(ct);
        await db.Materials.ExecuteDeleteAsync(ct);
        await db.Suppliers.ExecuteDeleteAsync(ct);
        await db.Patients.ExecuteDeleteAsync(ct);
        await db.Doctors.ExecuteDeleteAsync(ct);
        await db.AuditLogs.ExecuteDeleteAsync(ct);

        // Fresh default materials catalog at zero stock; only settings and branding stay as they are.
        await CatalogSeeder.SeedAsync(db, ct);

        db.AuditLogs.Add(AuditLog.Create("TestDataCleared", "Database", "-"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Files on disk are wiped only after the database transaction succeeded.
        ClearDirectory(AppPaths.CaseFiles);
        ClearDirectory(AppPaths.Invoices);
        ClearDirectory(AppPaths.Receipts);
    }

    private static void ClearDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.EnumerateFiles(path)) File.Delete(file);
        foreach (var dir in Directory.EnumerateDirectories(path)) Directory.Delete(dir, recursive: true);
    }
}

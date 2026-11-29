using DentalLab.Application;
using DentalLab.Application.Abstractions;
using DentalLab.Application.Suppliers;
using DentalLab.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

public sealed class SupplierService(
    IDbContextFactory<DentalLabDbContext> factory,
    IValidator<SupplierInput> validator) : ISupplierService
{
    public async Task<IReadOnlyList<SupplierRow>> SearchAsync(string? term, bool activeOnly, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        IQueryable<Supplier> query = db.Suppliers.AsNoTracking();
        if (activeOnly) query = query.Where(s => s.IsActive);

        var text = term?.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            var like = $"%{EscapeLike(text)}%";
            query = query.Where(s => EF.Functions.Like(s.Name, like, "\\") ||
                                     (s.NameAr != null && EF.Functions.Like(s.NameAr, like, "\\")) ||
                                     (s.Phone != null && EF.Functions.Like(s.Phone, like, "\\")));
        }

        var rows = await query.OrderBy(s => s.Name)
            .Select(s => new
            {
                s.Id, s.Name, s.NameAr, s.Phone, s.Notes, s.IsActive,
                ItemCount = db.Materials.Count(m => m.SupplierId == s.Id)
            }).ToListAsync(ct);

        return rows.Select(r => new SupplierRow(r.Id, r.Name, r.NameAr, r.Phone, r.Notes, r.IsActive, r.ItemCount)).ToList();
    }

    public async Task<SupplierRow?> GetAsync(int id, CancellationToken ct = default)
    {
        var rows = await SearchAsync(null, activeOnly: false, ct);
        return rows.FirstOrDefault(r => r.Id == id);
    }

    public async Task<int> CreateAsync(SupplierInput input, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var name = input.Name.Trim().ToLower();
        if (await db.Suppliers.AnyAsync(s => s.Name.ToLower() == name, ct)) throw Fail("Name", "DuplicateName");

        var supplier = Supplier.Create(input.Name, input.NameAr, input.Phone, input.Notes, input.IsActive);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        db.AuditLogs.Add(AuditLog.Create("SupplierCreated", nameof(Supplier), supplier.Id.ToString()));
        await db.SaveChangesAsync(ct);
        return supplier.Id;
    }

    public async Task UpdateAsync(int id, SupplierInput input, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw Fail("SupplierId", "SupplierNotFound");

        var name = input.Name.Trim().ToLower();
        if (await db.Suppliers.AnyAsync(s => s.Id != id && s.Name.ToLower() == name, ct)) throw Fail("Name", "DuplicateName");

        supplier.Update(input.Name, input.NameAr, input.Phone, input.Notes, input.IsActive);
        db.AuditLogs.Add(AuditLog.Create("SupplierUpdated", nameof(Supplier), id.ToString()));
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<LookupItem>> LookupAsync(bool activeOnly, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Suppliers.AsNoTracking();
        if (activeOnly) query = query.Where(s => s.IsActive);
        return await query.OrderBy(s => s.Name).Take(1000)
            .Select(s => new LookupItem(s.Id, s.Name)).ToListAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw Fail("Id", "SupplierNotFound");

        var hasHistory = await db.Materials.AnyAsync(m => m.SupplierId == id, ct)
            || await db.Expenses.AnyAsync(e => e.SupplierId == id, ct);
        if (hasHistory) throw Fail("Id", "SupplierHasHistory");

        db.Suppliers.Remove(supplier);
        db.AuditLogs.Add(AuditLog.Create("SupplierDeleted", nameof(Supplier), id.ToString(), $"Name={supplier.Name}"));
        await db.SaveChangesAsync(ct);
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static ValidationException Fail(string property, string code)
        => new([new ValidationFailure(property, code) { ErrorCode = code }]);
}

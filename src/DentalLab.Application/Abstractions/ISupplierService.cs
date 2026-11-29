using DentalLab.Application.Suppliers;

namespace DentalLab.Application.Abstractions;

public interface ISupplierService
{
    Task<IReadOnlyList<SupplierRow>> SearchAsync(string? term, bool activeOnly, CancellationToken ct = default);
    Task<SupplierRow?> GetAsync(int id, CancellationToken ct = default);
    Task<int> CreateAsync(SupplierInput input, CancellationToken ct = default);
    Task UpdateAsync(int id, SupplierInput input, CancellationToken ct = default);
    /// <summary>Permanently removes a supplier with no linked items or expenses. Throws a ValidationException (SupplierHasHistory) when links exist; deactivate those instead.</summary>
    Task DeleteAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<LookupItem>> LookupAsync(bool activeOnly, CancellationToken ct = default);
}

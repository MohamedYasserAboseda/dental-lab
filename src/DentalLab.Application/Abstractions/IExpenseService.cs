using DentalLab.Application.Doctors;
using DentalLab.Application.Expenses;

namespace DentalLab.Application.Abstractions;

public interface IExpenseService
{
    Task<PagedResult<ExpenseRow>> SearchAsync(ExpenseQuery query, CancellationToken ct = default);
    Task<ExpenseRow?> GetAsync(int id, CancellationToken ct = default);
    Task<int> CreateAsync(ExpenseInput input, CancellationToken ct = default);
    Task UpdateAsync(int id, ExpenseInput input, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
    Task<ExpenseSummary> GetSummaryAsync(DateTime from, DateTime to, CancellationToken ct = default);
}

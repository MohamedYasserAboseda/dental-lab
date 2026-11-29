using DentalLab.Application.Abstractions;
using DentalLab.Application.Doctors;
using DentalLab.Application.Expenses;
using DentalLab.Domain;
using DentalLab.Domain.Entities;
using DentalLab.Domain.Services;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

public sealed class ExpenseService(
    IDbContextFactory<DentalLabDbContext> factory,
    IValidator<ExpenseInput> validator) : IExpenseService
{
    public async Task<PagedResult<ExpenseRow>> SearchAsync(ExpenseQuery query, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var q = Filter(db.Expenses.AsNoTracking(), query);

        var total = await q.CountAsync(ct);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 200);

        var rows = await q.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(e => new ExpenseRow(e.Id, e.Number, e.Date, e.Category, e.Amount, e.Method,
                e.SupplierId, e.Supplier!.Name, e.Description, e.Notes))
            .ToListAsync(ct);

        return new PagedResult<ExpenseRow>(rows, total);
    }

    public async Task<ExpenseRow?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Expenses.AsNoTracking().Where(e => e.Id == id)
            .Select(e => new ExpenseRow(e.Id, e.Number, e.Date, e.Category, e.Amount, e.Method,
                e.SupplierId, e.Supplier!.Name, e.Description, e.Notes))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<int> CreateAsync(ExpenseInput input, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (input.SupplierId is int supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            throw Fail("SupplierId", "SupplierNotFound");

        var number = await NextNumberAsync(db, ct);
        var expense = Expense.Create(number, input.Date, input.Category, input.Amount, input.Method,
            input.SupplierId, input.Description, input.Notes);
        db.Expenses.Add(expense);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(AuditLog.Create("ExpenseCreated", nameof(Expense), expense.Id.ToString(),
            $"{expense.Number} {expense.Category} {expense.Amount}"));
        await db.SaveChangesAsync(ct);
        return expense.Id;
    }

    public async Task UpdateAsync(int id, ExpenseInput input, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw Fail("ExpenseId", "ExpenseNotFound");
        if (input.SupplierId is int supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            throw Fail("SupplierId", "SupplierNotFound");

        expense.Update(input.Date, input.Category, input.Amount, input.Method, input.SupplierId, input.Description, input.Notes);
        db.AuditLogs.Add(AuditLog.Create("ExpenseUpdated", nameof(Expense), id.ToString()));
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw Fail("ExpenseId", "ExpenseNotFound");

        db.Expenses.Remove(expense);
        db.AuditLogs.Add(AuditLog.Create("ExpenseDeleted", nameof(Expense), id.ToString(),
            $"{expense.Number} {expense.Category} {expense.Amount}"));
        await db.SaveChangesAsync(ct);
    }

    public async Task<ExpenseSummary> GetSummaryAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        // decimals are summed in memory: SQLite cannot aggregate them in SQL
        var rows = await Filter(db.Expenses.AsNoTracking(), new ExpenseQuery(null, null, from, to, 1, 1))
            .Select(e => new { e.Category, e.Amount }).ToListAsync(ct);

        var byCategory = rows.GroupBy(r => r.Category)
            .Select(g => new CategoryTotal(g.Key, Money.Round(g.Sum(r => r.Amount))))
            .OrderByDescending(c => c.Amount).ToList();

        return new ExpenseSummary(Money.Round(rows.Sum(r => r.Amount)), rows.Count, byCategory);
    }

    private static IQueryable<Expense> Filter(IQueryable<Expense> query, ExpenseQuery q)
    {
        var from = q.From.Date;
        var to = q.To.Date;
        query = query.Where(e => e.Date >= from && e.Date <= to);
        if (q.Category is ExpenseCategory category) query = query.Where(e => e.Category == category);

        var term = q.Term?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var like = $"%{EscapeLike(term)}%";
            query = query.Where(e => EF.Functions.Like(e.Description, like, "\\") ||
                                     EF.Functions.Like(e.Number, like, "\\") ||
                                     (e.Notes != null && EF.Functions.Like(e.Notes, like, "\\")));
        }
        return query;
    }

    private static async Task<string> NextNumberAsync(DentalLabDbContext db, CancellationToken ct)
    {
        var year = DateTime.Now.Year;
        var prefix = DocumentNumber.Prefix(DocumentNumber.Expense, year);
        var last = await db.Expenses.Where(e => e.Number.StartsWith(prefix))
            .OrderByDescending(e => e.Number).Select(e => e.Number).FirstOrDefaultAsync(ct);
        return DocumentNumber.Format(DocumentNumber.Expense, year, last is null ? 1 : DocumentNumber.ParseSequence(last) + 1);
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static ValidationException Fail(string property, string code)
        => new([new ValidationFailure(property, code) { ErrorCode = code }]);
}

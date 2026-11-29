using DentalLab.Domain.Entities;
using FluentValidation;

namespace DentalLab.Application.Expenses;

public sealed record ExpenseQuery(string? Term, ExpenseCategory? Category, DateTime From, DateTime To, int Page, int PageSize);

public sealed record ExpenseRow(
    int Id, string Number, DateTime Date, ExpenseCategory Category, decimal Amount, PaymentMethod Method,
    int? SupplierId, string? SupplierName, string Description, string? Notes);

public sealed record ExpenseInput(
    DateTime Date, ExpenseCategory Category, decimal Amount, PaymentMethod Method,
    int? SupplierId, string Description, string? Notes);

public sealed record CategoryTotal(ExpenseCategory Category, decimal Amount);

public sealed record ExpenseSummary(decimal Total, int Count, IReadOnlyList<CategoryTotal> ByCategory);

public sealed class ExpenseInputValidator : AbstractValidator<ExpenseInput>
{
    public ExpenseInputValidator()
    {
        RuleFor(x => x.Date).NotEmpty().WithErrorCode("DateRequired");
        RuleFor(x => x.Category).IsInEnum().WithErrorCode("CategoryInvalid");
        RuleFor(x => x.Amount).InclusiveBetween(0.01m, 100_000_000m).WithErrorCode("AmountRange");
        RuleFor(x => x.Method).IsInEnum().WithErrorCode("MethodInvalid");
        RuleFor(x => x.Description).NotEmpty().WithErrorCode("DescriptionRequired");
        RuleFor(x => x.Description).MaximumLength(300).WithErrorCode("DescriptionTooLong");
        RuleFor(x => x.Notes!).MaximumLength(1000).WithErrorCode("NotesTooLong").When(x => x.Notes is not null);
    }
}

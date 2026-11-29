using FluentValidation;

namespace DentalLab.Application.Suppliers;

public sealed record SupplierRow(int Id, string Name, string? NameAr, string? Phone, string? Notes, bool IsActive, int ItemCount)
{
    public string Display(bool arabic) => arabic && !string.IsNullOrWhiteSpace(NameAr) ? NameAr! : Name;
}

public sealed record SupplierInput(string Name, string? NameAr, string? Phone, string? Notes, bool IsActive);

public sealed class SupplierInputValidator : AbstractValidator<SupplierInput>
{
    public SupplierInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithErrorCode("NameRequired");
        RuleFor(x => x.Name).MaximumLength(150).WithErrorCode("NameTooLong");
        RuleFor(x => x.NameAr!).MaximumLength(150).WithErrorCode("NameTooLong").When(x => x.NameAr is not null);
        RuleFor(x => x.Phone!).MaximumLength(30).WithErrorCode("PhoneInvalid").When(x => x.Phone is not null);
        RuleFor(x => x.Notes!).MaximumLength(1000).WithErrorCode("NotesTooLong").When(x => x.Notes is not null);
    }
}

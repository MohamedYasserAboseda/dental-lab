namespace DentalLab.Domain.Entities;

public enum ExpenseCategory
{
    Materials = 1,
    Rent = 2,
    Salaries = 3,
    Utilities = 4,
    Equipment = 5,
    Maintenance = 6,
    Transport = 7,
    Marketing = 8,
    Other = 9
}

/// <summary>Money the lab spent: materials, rent, wages and so on. Feeds the profitability report.</summary>
public class Expense
{
    public int Id { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public DateTime Date { get; private set; }
    public ExpenseCategory Category { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public int? SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; }

    private Expense() { }

    public static Expense Create(string number, DateTime date, ExpenseCategory category, decimal amount,
        PaymentMethod method, int? supplierId, string description, string? notes, DateTime? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(number)) throw new ArgumentException("Expense number is required.", nameof(number));
        var e = new Expense { Number = number.Trim(), CreatedUtc = utcNow ?? DateTime.UtcNow };
        e.Apply(date, category, amount, method, supplierId, description, notes);
        return e;
    }

    public void Update(DateTime date, ExpenseCategory category, decimal amount, PaymentMethod method,
        int? supplierId, string description, string? notes)
        => Apply(date, category, amount, method, supplierId, description, notes);

    private void Apply(DateTime date, ExpenseCategory category, decimal amount, PaymentMethod method,
        int? supplierId, string description, string? notes)
    {
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (!Enum.IsDefined(method)) throw new ArgumentOutOfRangeException(nameof(method));
        amount = Money.Round(amount);
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive.");
        if (string.IsNullOrWhiteSpace(description)) throw new ArgumentException("A description is required.", nameof(description));

        Date = date.Date;
        Category = category;
        Amount = amount;
        Method = method;
        SupplierId = supplierId is > 0 ? supplierId : null;
        Description = description.Trim();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }
}

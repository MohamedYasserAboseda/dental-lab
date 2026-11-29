namespace DentalLab.Domain.Entities;

/// <summary>A vendor the lab buys materials and services from.</summary>
public class Supplier
{
    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public string? Phone { get; private set; }
    public string? Notes { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedUtc { get; private set; }

    private Supplier() { }

    public static Supplier Create(string name, string? nameAr, string? phone, string? notes, bool isActive, DateTime? utcNow = null)
    {
        var s = new Supplier { CreatedUtc = utcNow ?? DateTime.UtcNow };
        s.Update(name, nameAr, phone, notes, isActive);
        return s;
    }

    public void Update(string name, string? nameAr, string? phone, string? notes, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Supplier name is required.", nameof(name));
        Name = name.Trim();
        NameAr = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        IsActive = isActive;
    }
}

public enum StockMovementKind { Receipt = 1, Issue = 2, Adjustment = 3 }

/// <summary>One change to a material's stock. Quantity is always positive; Kind gives the direction.</summary>
public class StockMovement
{
    public int Id { get; private set; }
    public int MaterialId { get; private set; }
    public Material? Material { get; private set; }
    public DateTime DateUtc { get; private set; }
    public StockMovementKind Kind { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitCost { get; private set; }
    /// <summary>Quantity on hand right after this movement.</summary>
    public decimal BalanceAfter { get; private set; }
    public string? Note { get; private set; }
    public DateTime CreatedUtc { get; private set; }

    private StockMovement() { }

    public static StockMovement Create(int materialId, StockMovementKind kind, decimal quantity, decimal unitCost,
        decimal balanceAfter, DateTime dateUtc, string? note, DateTime? utcNow = null)
    {
        if (materialId <= 0) throw new ArgumentException("A stock movement belongs to a material.", nameof(materialId));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        quantity = Money.Round(quantity);
        unitCost = Money.Round(unitCost);
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        if (unitCost < 0) throw new ArgumentOutOfRangeException(nameof(unitCost), "Unit cost cannot be negative.");

        return new StockMovement
        {
            MaterialId = materialId,
            Kind = kind,
            Quantity = quantity,
            UnitCost = unitCost,
            BalanceAfter = Money.Round(balanceAfter),
            DateUtc = dateUtc.Date,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedUtc = utcNow ?? DateTime.UtcNow
        };
    }
}

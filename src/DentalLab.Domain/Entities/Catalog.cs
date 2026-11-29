namespace DentalLab.Domain.Entities;

public class RestorationType
{
    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public decimal DefaultUnitPrice { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int SortOrder { get; private set; }

    private RestorationType() { }

    public static RestorationType Create(string name, string? nameAr, decimal price, bool isActive, int sortOrder = 0)
    {
        var r = new RestorationType { SortOrder = sortOrder };
        r.Update(name, nameAr, price, isActive);
        return r;
    }

    public void Update(string name, string? nameAr, decimal price, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.", nameof(name));
        if (price < 0) throw new ArgumentOutOfRangeException(nameof(price), "Price cannot be negative.");
        Name = name.Trim();
        NameAr = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        DefaultUnitPrice = Money.Round(price);
        IsActive = isActive;
    }
}

public class Material
{
    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int SortOrder { get; private set; }

    // Stock (see InventoryService). Quantities use 2 decimals, same as money.
    public string? Unit { get; private set; }
    public decimal QuantityOnHand { get; private set; }
    public decimal ReorderLevel { get; private set; }
    /// <summary>Moving average cost per unit, kept in step by Receive().</summary>
    public decimal AverageCost { get; private set; }
    public int? SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }

    public bool IsLowStock => ReorderLevel > 0 && QuantityOnHand <= ReorderLevel;
    public decimal StockValue => Money.Round(QuantityOnHand * AverageCost);

    private Material() { }

    public static Material Create(string name, string? nameAr, bool isActive, int sortOrder = 0)
    {
        var m = new Material { SortOrder = sortOrder };
        m.Update(name, nameAr, isActive);
        return m;
    }

    public void Update(string name, string? nameAr, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.", nameof(name));
        Name = name.Trim();
        NameAr = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        IsActive = isActive;
    }

    /// <summary>Unit label, reorder threshold and preferred supplier. Stock itself only changes through the methods below.</summary>
    public void SetStockSettings(string? unit, decimal reorderLevel, int? supplierId)
    {
        reorderLevel = Money.Round(reorderLevel);
        if (reorderLevel < 0) throw new ArgumentOutOfRangeException(nameof(reorderLevel), "Reorder level cannot be negative.");
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        ReorderLevel = reorderLevel;
        SupplierId = supplierId is > 0 ? supplierId : null;
    }

    /// <summary>Adds stock and folds the purchase cost into the moving average.</summary>
    public void Receive(decimal quantity, decimal unitCost)
    {
        quantity = Money.Round(quantity);
        unitCost = Money.Round(unitCost);
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        if (unitCost < 0) throw new ArgumentOutOfRangeException(nameof(unitCost), "Unit cost cannot be negative.");

        var newQuantity = Money.Round(QuantityOnHand + quantity);
        AverageCost = newQuantity > 0
            ? Money.Round(((QuantityOnHand * AverageCost) + (quantity * unitCost)) / newQuantity)
            : unitCost;
        QuantityOnHand = newQuantity;
    }

    /// <summary>Takes stock out (used on cases, wasted, and so on).</summary>
    public void Issue(decimal quantity)
    {
        quantity = Money.Round(quantity);
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        if (quantity > QuantityOnHand) throw new InvalidOperationException("Not enough stock on hand.");
        QuantityOnHand = Money.Round(QuantityOnHand - quantity);
    }

    /// <summary>Sets the stock to what a physical count found.</summary>
    public void AdjustTo(decimal countedQuantity)
    {
        countedQuantity = Money.Round(countedQuantity);
        if (countedQuantity < 0) throw new ArgumentOutOfRangeException(nameof(countedQuantity), "Counted quantity cannot be negative.");
        QuantityOnHand = countedQuantity;
    }
}

/// <summary>Price agreed with one doctor for one restoration type. Overrides the default price.</summary>
public class DoctorPrice
{
    public int Id { get; private set; }
    public int DoctorId { get; private set; }
    public int RestorationTypeId { get; private set; }
    public decimal UnitPrice { get; private set; }

    private DoctorPrice() { }

    public static DoctorPrice Create(int doctorId, int restorationTypeId, decimal price)
    {
        var d = new DoctorPrice { DoctorId = doctorId, RestorationTypeId = restorationTypeId };
        d.SetPrice(price);
        return d;
    }

    public void SetPrice(decimal price)
    {
        if (price < 0) throw new ArgumentOutOfRangeException(nameof(price));
        UnitPrice = Money.Round(price);
    }
}

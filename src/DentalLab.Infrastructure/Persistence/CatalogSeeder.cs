using System.Linq.Expressions;
using DentalLab.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DentalLab.Infrastructure.Persistence;

/// <summary>
/// Seeds the shipped inventory catalog. Only materials are pre-filled: every other data type
/// (restoration types included) starts empty so each lab enters its own.
/// </summary>
public static class CatalogSeeder
{
    /// <summary>The original placeholder inventory items, replaced by <see cref="DefaultMaterials"/>.</summary>
    private static readonly string[] LegacyMaterialNames =
        ["Zirconia", "Lithium Disilicate", "Metal Ceramic", "Acrylic", "PMMA", "Other"];

    /// <summary>The first realistic defaults, superseded by shade variants in the current list.</summary>
    private static readonly string[] SupersededMaterialNames =
        ["Zirconia Disc 98mm", "Lithium Disilicate Ingots (E.max)"];

    /// <summary>Common lab consumables shipped in every install (and added by the upgrade below). Stock stays 0.</summary>
    private static readonly (string en, string ar, string unit)[] DefaultMaterials =
    [
        // Porcelain powders and ceramics, by shade
        ("Vita Porcelain Powder A2", "بودرة بورسلين فيتا A2", "علبة"),
        ("Vita Porcelain Powder A3", "بودرة بورسلين فيتا A3", "علبة"),
        ("Vita Porcelain Powder B2", "بودرة بورسلين فيتا B2", "علبة"),
        ("GC Initial Porcelain Powder A2", "بودرة جي سي إنيشيال A2", "علبة"),
        ("GC Initial Porcelain Powder A3", "بودرة جي سي إنيشيال A3", "علبة"),
        ("Porcelain Glaze", "جليز بورسلين", "علبة"),
        ("Porcelain Stains Kit", "طقم ألوان بورسلين (ستينز)", "طقم"),
        // Zirconia discs and pressable ingots, by shade
        ("Zirconia Disc 98mm A2", "قرص زيركونيا ٩٨ مم A2", "قرص"),
        ("Zirconia Disc 98mm A3", "قرص زيركونيا ٩٨ مم A3", "قرص"),
        ("Zirconia Disc 98mm White", "قرص زيركونيا ٩٨ مم أبيض", "قرص"),
        ("Lithium Disilicate Ingots (E.max) A2", "سبائك إي ماكس A2", "عبوة"),
        ("Lithium Disilicate Ingots (E.max) A3", "سبائك إي ماكس A3", "عبوة"),
        // Alloys
        ("PFM Metal Alloy", "سبيكة معدن للبورسلين", "جرام"),
        ("Soldering Alloy", "سبيكة لحام", "جرام"),
        // Acrylic and PMMA
        ("Acrylic Powder", "بودرة أكريل", "عبوة"),
        ("Acrylic Liquid (Monomer)", "سائل أكريل (مونومر)", "زجاجة"),
        ("Soft Acrylic (Relining)", "أكريل سوفت (تبطين)", "عبوة"),
        ("PMMA Disc (Temporary)", "قرص PMMA مؤقت", "قرص"),
        ("Separating Liquid", "سائل عزل", "زجاجة"),
        // Gypsum
        ("Dental Stone Type IV", "جبس ستون", "كجم"),
        ("Die Stone", "جبس داي", "كجم"),
        ("Plaster Type II", "جبس بلاستر عادي", "كجم"),
        // Wax and investment
        ("Modelling Wax", "شمع موديل", "علبة"),
        ("Investment Material", "مادة استثمار", "عبوة"),
        ("Investment Liquid", "سائل استثمار", "زجاجة"),
        // Small bench consumables
        ("Die Pins", "دبابيس داي", "علبة"),
        ("Articulating Paper", "ورق عضة", "علبة"),
        ("Polishing Kit", "طقم تلميع", "طقم")
    ];

    public static async Task SeedAsync(DentalLabDbContext db, CancellationToken ct = default)
    {
        if (!await db.Materials.AnyAsync(ct))
        {
            for (var i = 0; i < DefaultMaterials.Length; i++)
            {
                var m = Material.Create(DefaultMaterials[i].en, DefaultMaterials[i].ar, true, i);
                m.SetStockSettings(DefaultMaterials[i].unit, 0m, null);
                db.Materials.Add(m);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Replaces earlier placeholder inventory items with the shipped defaults above.
    /// Idempotent; safe to run at every startup. An old row is removed only when completely
    /// untouched: zero stock and zero cost, no reorder level or supplier set, no stock
    /// movements, and no case using it (the v1 placeholders also had no unit, so a set unit
    /// counts as an edit there). Anything the lab edited or used stays exactly as it is;
    /// missing default items are added by name (names are unique, so nothing is duplicated).
    /// </summary>
    public static async Task UpgradeInventoryDefaultsAsync(DentalLabDbContext db, CancellationToken ct = default)
    {
        var changed = await RemoveIfUntouchedAsync(db, m => LegacyMaterialNames.Contains(m.Name) && m.Unit == null, ct);
        changed |= await RemoveIfUntouchedAsync(db, m => SupersededMaterialNames.Contains(m.Name), ct);

        var existing = new HashSet<string>(
            await db.Materials.Select(m => m.Name).ToListAsync(ct), StringComparer.OrdinalIgnoreCase);
        var nextOrder = (await db.Materials.MaxAsync(m => (int?)m.SortOrder, ct)) ?? -1;
        foreach (var (en, ar, unit) in DefaultMaterials)
        {
            if (existing.Contains(en)) continue;
            var m = Material.Create(en, ar, true, ++nextOrder);
            m.SetStockSettings(unit, 0m, null);
            db.Materials.Add(m);
            existing.Add(en);
            changed = true;
        }

        if (changed) await db.SaveChangesAsync(ct);
    }

    private static async Task<bool> RemoveIfUntouchedAsync(
        DentalLabDbContext db, Expression<Func<Material, bool>> matches, CancellationToken ct)
    {
        var removed = false;
        foreach (var m in await db.Materials.Where(matches).ToListAsync(ct))
        {
            var untouched = m.QuantityOnHand == 0 && m.AverageCost == 0 && m.ReorderLevel == 0
                && m.SupplierId == null
                && !await db.StockMovements.AnyAsync(s => s.MaterialId == m.Id, ct)
                && !await db.Cases.AnyAsync(c => c.MaterialId == m.Id, ct);
            if (untouched)
            {
                db.Materials.Remove(m);
                removed = true;
            }
        }
        return removed;
    }
}

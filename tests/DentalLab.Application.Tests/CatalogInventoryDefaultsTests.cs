using DentalLab.Domain.Entities;
using DentalLab.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DentalLab.Application.Tests;

/// <summary>The realistic-inventory upgrade: fresh seed content and safe replacement of the v1 placeholders.</summary>
public sealed class CatalogInventoryDefaultsTests : IDisposable
{
    private static readonly string[] LegacyNames = ["Zirconia", "Lithium Disilicate", "Metal Ceramic", "Acrylic", "PMMA", "Other"];

    private readonly SqliteConnection _conn = new("Data Source=:memory:");

    public CatalogInventoryDefaultsTests() => _conn.Open();

    public void Dispose() => _conn.Dispose();

    private async Task<DentalLabDbContext> FreshDbAsync()
    {
        var db = new DentalLabDbContext(new DbContextOptionsBuilder<DentalLabDbContext>().UseSqlite(_conn).Options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static async Task AddLegacyMaterialsAsync(DentalLabDbContext db)
    {
        for (var i = 0; i < LegacyNames.Length; i++)
            db.Materials.Add(Material.Create(LegacyNames[i], null, true, i));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task FreshSeed_CreatesRealisticMaterialsWithUnits()
    {
        await using var db = await FreshDbAsync();
        await CatalogSeeder.SeedAsync(db);

        var materials = await db.Materials.OrderBy(m => m.SortOrder).ToListAsync();

        Assert.Equal(28, materials.Count);
        Assert.All(materials, m => Assert.False(string.IsNullOrWhiteSpace(m.NameAr)));
        Assert.All(materials, m => Assert.False(string.IsNullOrWhiteSpace(m.Unit)));
        Assert.All(materials, m => Assert.Equal(0m, m.QuantityOnHand));
        Assert.Contains(materials, m => m.Name.Contains("Vita"));
        Assert.Contains(materials, m => m.Name.Contains("Zirconia"));
    }

    [Fact]
    public async Task Upgrade_RemovesUntouchedLegacyAndAddsDefaults()
    {
        await using var db = await FreshDbAsync();
        await AddLegacyMaterialsAsync(db);

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        var names = await db.Materials.Select(m => m.Name).ToListAsync();
        Assert.Equal(28, names.Count);
        Assert.DoesNotContain(names, n => LegacyNames.Contains(n));
        Assert.Contains("Vita Porcelain Powder A3", names);
    }

    [Fact]
    public async Task Upgrade_KeepsEditedLegacyItem()
    {
        await using var db = await FreshDbAsync();
        await AddLegacyMaterialsAsync(db);
        var acrylic = await db.Materials.SingleAsync(m => m.Name == "Acrylic");
        acrylic.SetStockSettings("g", 5, null);
        await db.SaveChangesAsync();

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        var names = await db.Materials.Select(m => m.Name).ToListAsync();
        Assert.Contains("Acrylic", names);
        Assert.DoesNotContain("Zirconia", names);
        Assert.Equal(29, names.Count);
    }

    [Fact]
    public async Task Upgrade_KeepsLegacyItemWithStockMovements()
    {
        await using var db = await FreshDbAsync();
        await AddLegacyMaterialsAsync(db);
        var pmma = await db.Materials.SingleAsync(m => m.Name == "PMMA");
        pmma.Receive(2, 150);
        db.StockMovements.Add(StockMovement.Create(pmma.Id, StockMovementKind.Receipt, 2, 150,
            pmma.QuantityOnHand, DateTime.UtcNow, null));
        await db.SaveChangesAsync();

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        var kept = await db.Materials.SingleOrDefaultAsync(m => m.Name == "PMMA");
        Assert.NotNull(kept);
        Assert.Equal(2m, kept.QuantityOnHand);
        Assert.DoesNotContain(await db.Materials.Select(m => m.Name).ToListAsync(), n => n == "Metal Ceramic");
    }

    [Fact]
    public async Task Upgrade_KeepsLegacyItemUsedByCase()
    {
        await using var db = await FreshDbAsync();
        await AddLegacyMaterialsAsync(db);
        var doctor = Doctor.Create("Dr A", null, null, null, null, null, 0, true);
        db.Doctors.Add(doctor);
        await db.SaveChangesAsync();
        var patient = Patient.Create("P1", doctor.Id, null, null);
        var type = RestorationType.Create("Zirconia", "زيركون", 0m, true, 0);
        db.Patients.Add(patient);
        db.RestorationTypes.Add(type);
        await db.SaveChangesAsync();
        var zirconia = await db.Materials.SingleAsync(m => m.Name == "Zirconia");
        db.Cases.Add(LabCase.Create("C-1", doctor.Id, patient.Id, type.Id, zirconia.Id,
            "A2", 1, 100, 0, DateTime.Today.AddDays(5), null, [11], DateTime.UtcNow));
        await db.SaveChangesAsync();

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        Assert.NotNull(await db.Materials.SingleOrDefaultAsync(m => m.Name == "Zirconia"));
        Assert.Null(await db.Materials.SingleOrDefaultAsync(m => m.Name == "PMMA"));
    }

    [Fact]
    public async Task Upgrade_ReplacesSupersededDefaultsWithShadeVariants()
    {
        await using var db = await FreshDbAsync();
        // Rows exactly as the first realistic seed shipped them (unit set, zero stock, untouched).
        var disc = Material.Create("Zirconia Disc 98mm", "قرص زيركونيا ٩٨ مم", true, 2);
        disc.SetStockSettings("قرص", 0m, null);
        db.Materials.Add(disc);
        await db.SaveChangesAsync();

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        var names = await db.Materials.Select(m => m.Name).ToListAsync();
        Assert.DoesNotContain("Zirconia Disc 98mm", names);
        Assert.Contains("Zirconia Disc 98mm A2", names);
        Assert.Equal(28, names.Count);
    }

    [Fact]
    public async Task Upgrade_KeepsSupersededDefaultOnceStocked()
    {
        await using var db = await FreshDbAsync();
        var disc = Material.Create("Zirconia Disc 98mm", "قرص زيركونيا ٩٨ مم", true, 2);
        disc.SetStockSettings("قرص", 0m, null);
        db.Materials.Add(disc);
        await db.SaveChangesAsync();
        disc.Receive(1, 900);
        db.StockMovements.Add(StockMovement.Create(disc.Id, StockMovementKind.Receipt, 1, 900,
            disc.QuantityOnHand, DateTime.UtcNow, null));
        await db.SaveChangesAsync();

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        var kept = await db.Materials.SingleOrDefaultAsync(m => m.Name == "Zirconia Disc 98mm");
        Assert.NotNull(kept);
        Assert.Equal(1m, kept.QuantityOnHand);
    }

    [Fact]
    public async Task Upgrade_IsIdempotent()
    {
        await using var db = await FreshDbAsync();
        await AddLegacyMaterialsAsync(db);

        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);
        await CatalogSeeder.UpgradeInventoryDefaultsAsync(db);

        Assert.Equal(28, await db.Materials.CountAsync());
    }
}

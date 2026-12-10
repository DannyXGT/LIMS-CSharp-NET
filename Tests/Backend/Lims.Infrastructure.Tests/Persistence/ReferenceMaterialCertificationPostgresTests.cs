using Lims.Application.ReferenceMaterials;
using Lims.Contracts.ReferenceMaterials;
using Lims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class ReferenceMaterialCertificationPostgresTests
{
    [StockPostgresFact]
    public async Task CertificationSurvivesCreateReopenEditLegacyUpdateAndExplicitClear()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        var source = fixture.Source;
        var request = new CreateReferenceMaterialRequest("CRM certificación", "64-17-5", "CERT-TEST", source.MethodId,
            99.5m, "LOTE-TEST", "Marca independiente", new(2026, 1, 1), new(2099, 1, 1), 10, source.UnitId, 1,
            "20 °C", source.LocationId, Manufacturer: "  Fabricante de prueba  ", CertifyingBody: " Ente de prueba ", AccreditationNumber: " LAB/ISO-17034-123 ");
        Guid id;
        await using (var db = fixture.Context())
        {
            var created = await Service(db).CreateAsync(request, 42, default);
            Assert.True(created.IsSuccess, created.Error?.Message);
            id = created.Value!.Id;
        }
        await using (var reopened = fixture.Context())
        {
            var service = Service(reopened);
            var detail = (await service.GetAsync(id, default)).Value!;
            Assert.Equal("Fabricante de prueba", detail.Manufacturer);
            Assert.Equal("Ente de prueba", detail.CertifyingBody);
            Assert.Equal("LAB/ISO-17034-123", detail.AccreditationNumber);
            Assert.Equal("Marca independiente", detail.Brand);
            // Requests from older clients omit the new properties and must preserve them.
            var legacy = Update(detail);
            var preserved = await service.UpdateAsync(id, legacy, 84, default);
            Assert.True(preserved.IsSuccess, preserved.Error?.Message);
            Assert.Equal(detail.Manufacturer, preserved.Value!.Manufacturer);
            var edited = await service.UpdateAsync(id, legacy with { Version = preserved.Value.Version,
                Manufacturer = "Otro fabricante", CertifyingBody = "Otro ente", AccreditationNumber = "ACC-456" }, 84, default);
            Assert.True(edited.IsSuccess, edited.Error?.Message);
        }
        await using (var reopened = fixture.Context())
        {
            var service = Service(reopened);
            var detail = (await service.GetAsync(id, default)).Value!;
            Assert.Equal("Otro fabricante", detail.Manufacturer);
            Assert.Equal("Otro ente", detail.CertifyingBody);
            Assert.Equal("ACC-456", detail.AccreditationNumber);
            Assert.Equal(42, detail.CreatedByUserId);
            Assert.Equal(84, detail.UpdatedByUserId);
            var cleared = await service.UpdateAsync(id, Update(detail) with { Manufacturer = "", CertifyingBody = "", AccreditationNumber = "" }, 84, default);
            Assert.True(cleared.IsSuccess, cleared.Error?.Message);
        }
        await using var final = fixture.Context();
        var saved = await final.ReferenceMaterials.AsNoTracking().SingleAsync(m => m.Id == id);
        Assert.Null(saved.Manufacturer); Assert.Null(saved.CertifyingBody); Assert.Null(saved.AccreditationNumber);
        Assert.Equal(10, saved.AvailableQuantity);
    }

    [StockPostgresFact]
    public async Task MigrationAddsNullableFieldsWithoutChangingExistingMaterial()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE reference_materials DROP COLUMN manufacturer, DROP COLUMN certifying_body, DROP COLUMN accreditation_number");
        // Seed only this isolated fixture's prerequisite history; never modify production history.
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" varchar(150) PRIMARY KEY, \"ProductVersion\" varchar(32)); INSERT INTO \"__EFMigrationsHistory\" VALUES ('20261209203854_AllowVolumeInventoriedStock', '10.0.10');");
        var scriptPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../artifacts/sql/reference_material_certification.sql"));
        var script = await File.ReadAllTextAsync(scriptPath);
        await db.Database.ExecuteSqlRawAsync(script);
        await db.Database.ExecuteSqlRawAsync(script);
        db.ChangeTracker.Clear();
        var material = await db.ReferenceMaterials.SingleAsync();
        Assert.Equal(fixture.Source.Id, material.Id);
        Assert.Equal(100, material.AvailableQuantity);
        Assert.Null(material.Manufacturer); Assert.Null(material.CertifyingBody); Assert.Null(material.AccreditationNumber);
    }

    private static ReferenceMaterialService Service(LimsDbContext db) => new(new ReferenceMaterialRepository(db), TimeProvider.System);
    private static UpdateReferenceMaterialRequest Update(ReferenceMaterialDetail d) => new(d.Name, d.CasNumber, d.CatalogNumber,
        d.MethodId, d.PurityPercent, d.Lot, d.Brand, d.ReceivedDate, d.ExpirationDate, d.PresentationQuantity,
        d.UnitId, d.PackageCount, d.StorageTemperature, d.LocationId, d.Version, d.Presentation, d.Commercial);
}

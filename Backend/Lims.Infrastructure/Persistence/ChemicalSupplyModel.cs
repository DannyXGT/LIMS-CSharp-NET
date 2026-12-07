using Lims.Contracts.ChemicalSupplies;
using Lims.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lims.Infrastructure.Persistence;

public sealed class ChemicalSupplyRow
{
    public Guid Id { get; set; }
    public Guid Version { get; set; }
    public ChemicalSupplyData Data { get; set; } = null!;
    public Guid? ReplacedById { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ChemicalSupplyAuditRow
{
    public Guid Id { get; set; }
    public Guid SupplyId { get; set; }
    public string Action { get; set; } = string.Empty;
    public int ActorUserId { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Reason { get; set; }
    public string? BeforeJson { get; set; }
    public string AfterJson { get; set; } = string.Empty;
}

internal static class ChemicalSupplyModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<ChemicalSupplyRow>(b =>
        {
            b.ToTable("chemical_supplies", t =>
            {
                t.HasCheckConstraint("ck_chemical_supplies_quantity", "\"ReceivedQuantity\" > 0 AND \"AvailableQuantity\" >= 0 AND \"AvailableQuantity\" <= \"ReceivedQuantity\"");
                t.HasCheckConstraint("ck_chemical_supplies_status", "\"Status\" IN ('Disponible','Cuarentena','Agotado','Vencido','Descartado') AND (\"Status\" <> 'Agotado' OR \"AvailableQuantity\" = 0)");
                t.HasCheckConstraint("ck_chemical_supplies_replacement", "\"ReplacedById\" IS NULL OR (\"ReplacedById\" <> \"Id\" AND \"Status\" = 'Descartado')");
            });
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<ChemicalSupplyRow>().WithMany().HasForeignKey(x => x.ReplacedById).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.IsDeleted, x.CreatedAt });
            b.OwnsOne(x => x.Data, d =>
            {
                // Existing lots and audit snapshots retain an unassigned laboratory until edited.
                d.Property(x => x.Laboratory).HasColumnName("Laboratory").HasMaxLength(60);
                d.Property(x => x.MethodName).HasColumnName("MethodName").HasMaxLength(200).IsRequired();
                d.Property(x => x.ReagentName).HasColumnName("ReagentName").HasMaxLength(300).IsRequired();
                d.Property(x => x.CasNumber).HasColumnName("CasNumber").HasMaxLength(60);
                d.Property(x => x.Manufacturer).HasColumnName("Manufacturer").HasMaxLength(200).IsRequired();
                d.Property(x => x.ProductCode).HasColumnName("ProductCode").HasMaxLength(100);
                d.Property(x => x.LotNumber).HasColumnName("LotNumber").HasMaxLength(100).IsRequired();
                d.Property(x => x.PurityGrade).HasColumnName("PurityGrade").HasMaxLength(100);
                d.Property(x => x.Concentration).HasColumnName("Concentration").HasMaxLength(150);
                d.Property(x => x.ReceivedDate).HasColumnName("ReceivedDate");
                d.Property(x => x.OpenedDate).HasColumnName("OpenedDate");
                d.Property(x => x.ManufacturerExpiryDate).HasColumnName("ManufacturerExpiryDate");
                d.Property(x => x.AfterOpeningExpiryDate).HasColumnName("AfterOpeningExpiryDate");
                d.Property(x => x.ReceivedQuantity).HasColumnName("ReceivedQuantity").HasPrecision(18, 6);
                d.Property(x => x.AvailableQuantity).HasColumnName("AvailableQuantity").HasPrecision(18, 6);
                d.Property(x => x.Unit).HasColumnName("Unit").HasMaxLength(30).IsRequired();
                d.Property(x => x.StorageConditions).HasColumnName("StorageConditions").HasMaxLength(500);
                d.Property(x => x.StorageLocation).HasColumnName("StorageLocation").HasMaxLength(200);
                d.Property(x => x.Status).HasColumnName("Status").HasMaxLength(30).IsRequired();
                d.Property(x => x.Responsible).HasColumnName("Responsible").HasMaxLength(200).IsRequired();
                d.Property(x => x.Notes).HasColumnName("Notes").HasMaxLength(4000);
                d.HasIndex(x => x.ReagentName);
                d.HasIndex(x => x.LotNumber);
            });
            b.Navigation(x => x.Data).IsRequired();
        });
        model.Entity<ChemicalSupplyAuditRow>(b =>
        {
            b.ToTable("chemical_supply_history"); b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Action).HasMaxLength(30).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(1200);
            b.Property(x => x.BeforeJson).HasColumnType("text");
            b.Property(x => x.AfterJson).HasColumnType("text").IsRequired();
            b.HasOne<ChemicalSupplyRow>().WithMany().HasForeignKey(x => x.SupplyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.SupplyId, x.At });
        });
    }
}

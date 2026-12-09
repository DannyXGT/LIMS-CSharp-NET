using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lims.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowVolumeInventoriedStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_quantities",
                table: "reference_preparations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_units",
                table: "reference_preparations");

            migrationBuilder.AddColumn<decimal>(
                name: "source_volume_taken",
                table: "reference_preparations",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_quantities",
                table: "reference_preparations",
                sql: "final_volume > 0 AND available_volume >= 0 AND available_volume <= final_volume AND (kind <> 'Stock' OR (target_concentration > 0 AND actual_concentration > 0 AND calculated_weight > 0 AND actual_weight > 0 AND source_total_quantity >= COALESCE(source_volume_taken, actual_weight)))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_units",
                table: "reference_preparations",
                sql: "final_volume_unit IN ('mL','L') AND (kind <> 'Stock' OR (concentration_unit IN ('mg/L','g/L','µg/L','µg/mL') AND actual_concentration_unit = concentration_unit AND ((source_unit IN ('g','mg','µg','μg','ug') AND source_volume_taken IS NULL AND calculated_weight_unit = source_unit AND actual_weight_unit = source_unit) OR (source_unit IN ('mL','L') AND source_volume_taken IS NOT NULL AND source_volume_taken > 0 AND calculated_weight_unit = 'mg' AND actual_weight_unit = 'mg'))))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $guard$ BEGIN IF EXISTS (SELECT 1 FROM reference_preparations WHERE source_volume_taken IS NOT NULL) THEN RAISE EXCEPTION 'Cannot remove measured source volumes from existing Stock records'; END IF; END $guard$;");
            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_quantities",
                table: "reference_preparations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_units",
                table: "reference_preparations");

            migrationBuilder.DropColumn(
                name: "source_volume_taken",
                table: "reference_preparations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_quantities",
                table: "reference_preparations",
                sql: "final_volume > 0 AND available_volume >= 0 AND available_volume <= final_volume AND (kind <> 'Stock' OR (target_concentration > 0 AND actual_concentration > 0 AND calculated_weight > 0 AND actual_weight > 0 AND source_total_quantity >= actual_weight))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_units",
                table: "reference_preparations",
                sql: "final_volume_unit IN ('mL','L') AND (kind <> 'Stock' OR (concentration_unit IN ('mg/L','g/L','µg/L','µg/mL') AND calculated_weight_unit = source_unit AND actual_weight_unit = source_unit AND actual_concentration_unit = concentration_unit AND source_unit IN ('g','mg','µg','μg','ug')))");
        }
    }
}

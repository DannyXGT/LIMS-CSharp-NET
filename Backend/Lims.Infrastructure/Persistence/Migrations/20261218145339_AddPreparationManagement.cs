using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // Generated migration operation arrays.

namespace Lims.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPreparationManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_kind_status",
                table: "reference_preparations");

            migrationBuilder.CreateTable(
                name: "reference_preparation_audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    preparation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    before_json = table.Column<string>(type: "jsonb", nullable: false),
                    after_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reference_preparation_audit", x => x.id);
                    table.ForeignKey(
                        name: "FK_reference_preparation_audit_reference_preparations_preparat~",
                        column: x => x.preparation_id,
                        principalTable: "reference_preparations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reference_preparation_audit_usuarios_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "permission_catalog",
                column: "permission_code",
                values: new object[]
                {
                    "aqs.archive",
                    "aqs.edit",
                    "curva.archive",
                    "curva.edit",
                    "intermedia.archive",
                    "intermedia.edit",
                    "stock.archive",
                    "stock.edit"
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_kind_status",
                table: "reference_preparations",
                sql: "kind IN ('Stock','Intermedia','Curva','AQS') AND status IN ('Active','Archived') AND (kind <> 'Stock' OR source_material_id IS NOT NULL) AND (kind = 'Stock' OR (source_material_id IS NULL AND method_id IS NOT NULL)) AND (kind NOT IN ('Curva','AQS') OR available_volume = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_reference_preparation_audit_actor_user_id",
                table: "reference_preparation_audit",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reference_preparation_audit_preparation_id_occurred_at",
                table: "reference_preparation_audit",
                columns: new[] { "preparation_id", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reference_preparation_audit");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reference_preparations_kind_status",
                table: "reference_preparations");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "aqs.archive");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "aqs.edit");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "curva.archive");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "curva.edit");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "intermedia.archive");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "intermedia.edit");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "stock.archive");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "stock.edit");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reference_preparations_kind_status",
                table: "reference_preparations",
                sql: "kind IN ('Stock','Intermedia','Curva','AQS') AND status = 'Active' AND (kind <> 'Stock' OR source_material_id IS NOT NULL) AND (kind = 'Stock' OR (source_material_id IS NULL AND method_id IS NOT NULL)) AND (kind NOT IN ('Curva','AQS') OR available_volume = 0)");
        }
    }
}

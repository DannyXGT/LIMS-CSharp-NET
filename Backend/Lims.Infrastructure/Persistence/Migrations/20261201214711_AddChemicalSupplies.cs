using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // Arrays are part of the scaffolded migration operations.

namespace Lims.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChemicalSupplies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chemical_supplies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    MethodName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ReagentName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CasNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Manufacturer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProductCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LotNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PurityGrade = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Concentration = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpenedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ManufacturerExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    AfterOpeningExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReceivedQuantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    AvailableQuantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Unit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    StorageConditions = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    StorageLocation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Responsible = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    ReplacedById = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chemical_supplies", x => x.Id);
                    table.CheckConstraint("ck_chemical_supplies_quantity", "\"ReceivedQuantity\" > 0 AND \"AvailableQuantity\" >= 0 AND \"AvailableQuantity\" <= \"ReceivedQuantity\"");
                    table.CheckConstraint("ck_chemical_supplies_replacement", "\"ReplacedById\" IS NULL OR (\"ReplacedById\" <> \"Id\" AND \"Status\" = 'Descartado')");
                    table.CheckConstraint("ck_chemical_supplies_status", "\"Status\" IN ('Disponible','Cuarentena','Agotado','Vencido','Descartado') AND (\"Status\" <> 'Agotado' OR \"AvailableQuantity\" = 0)");
                    table.ForeignKey(
                        name: "FK_chemical_supplies_chemical_supplies_ReplacedById",
                        column: x => x.ReplacedById,
                        principalTable: "chemical_supplies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "chemical_supply_history",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: true),
                    BeforeJson = table.Column<string>(type: "text", nullable: true),
                    AfterJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chemical_supply_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_chemical_supply_history_chemical_supplies_SupplyId",
                        column: x => x.SupplyId,
                        principalTable: "chemical_supplies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_chemical_supply_history_usuarios_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "permission_catalog",
                column: "permission_code",
                values: new object[]
                {
                    "chemical_supplies.create",
                    "chemical_supplies.delete",
                    "chemical_supplies.edit",
                    "chemical_supplies.replace",
                    "chemical_supplies.view"
                });

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supplies_IsDeleted_CreatedAt",
                table: "chemical_supplies",
                columns: new[] { "IsDeleted", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supplies_LotNumber",
                table: "chemical_supplies",
                column: "LotNumber");

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supplies_ReagentName",
                table: "chemical_supplies",
                column: "ReagentName");

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supplies_ReplacedById",
                table: "chemical_supplies",
                column: "ReplacedById");

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supply_history_ActorUserId",
                table: "chemical_supply_history",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_chemical_supply_history_SupplyId_At",
                table: "chemical_supply_history",
                columns: new[] { "SupplyId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chemical_supply_history");

            migrationBuilder.DropTable(
                name: "chemical_supplies");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "chemical_supplies.create");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "chemical_supplies.delete");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "chemical_supplies.edit");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "chemical_supplies.replace");

            migrationBuilder.DeleteData(
                table: "permission_catalog",
                keyColumn: "permission_code",
                keyValue: "chemical_supplies.view");
        }
    }
}

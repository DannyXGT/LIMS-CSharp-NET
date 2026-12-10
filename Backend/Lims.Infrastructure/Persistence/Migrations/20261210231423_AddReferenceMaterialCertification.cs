using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lims.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReferenceMaterialCertification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "accreditation_number",
                table: "reference_materials",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "certifying_body",
                table: "reference_materials",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "manufacturer",
                table: "reference_materials",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "accreditation_number",
                table: "reference_materials");

            migrationBuilder.DropColumn(
                name: "certifying_body",
                table: "reference_materials");

            migrationBuilder.DropColumn(
                name: "manufacturer",
                table: "reference_materials");
        }
    }
}

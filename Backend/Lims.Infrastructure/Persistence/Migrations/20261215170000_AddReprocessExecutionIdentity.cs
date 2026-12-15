using Lims.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lims.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LimsDbContext))]
[Migration("20261215170000_AddReprocessExecutionIdentity")]
public sealed class AddReprocessExecutionIdentity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ReprocessExecutionSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException(
        "La identidad independiente de reprocesos conserva historial. No se revierte eliminando ejecuciones.");
}

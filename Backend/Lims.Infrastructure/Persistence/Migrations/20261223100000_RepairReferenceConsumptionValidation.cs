using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lims.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LimsDbContext))]
[Migration("20261223100000_RepairReferenceConsumptionValidation")]
public sealed class RepairReferenceConsumptionValidation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        using var resource = typeof(RepairReferenceConsumptionValidation).Assembly.GetManifestResourceStream(
            "Lims.Infrastructure.Migrations.RepairReferenceConsumption.sql")
            ?? throw new InvalidOperationException("The reference consumption repair SQL resource is missing.");
        using var reader = new StreamReader(resource);
        var script = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        const string prefix = "BEGIN;\n";
        const string suffix = "\nCOMMIT;";
        if (!script.StartsWith(prefix, StringComparison.Ordinal) || !script.EndsWith(suffix, StringComparison.Ordinal))
            throw new InvalidOperationException("The reference consumption repair must have an explicit transaction wrapper.");
        migrationBuilder.Sql(script[prefix.Length..^suffix.Length]);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Do not restore the obsolete consumption validator: it rejects existing commercial, Curva and AQS records.");
}

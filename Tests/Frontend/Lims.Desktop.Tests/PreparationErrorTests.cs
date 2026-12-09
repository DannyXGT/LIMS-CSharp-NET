using Lims.Contracts.Errors;
using Lims.Desktop.Presentation;

namespace Lims.Desktop.Tests;

public sealed class PreparationErrorTests
{
    [Fact]
    public void SchemaFailureIsDistinguishedFromUnexpectedFailure()
    {
        var error = new ApiError(ErrorCodes.DatabaseSchemaOutOfDate, "Database details", "schema-check-123");
        var message = ReferenceMaterialErrors.PreparationMessage(error);
        Assert.Contains("actualizar el módulo de Preparaciones", message, StringComparison.Ordinal);
        Assert.Contains("Referencia de soporte: schema-check-123", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Database details", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DomainValidationIsPreservedAndMalformedSupportIdIsNotShown()
    {
        var message = ReferenceMaterialErrors.PreparationMessage(new ApiError(ErrorCodes.ValidationError,
            "No hay volumen suficiente.", "invalid\nreference"));
        Assert.Equal("No hay volumen suficiente.", message);
    }

    [Theory]
    [InlineData(ErrorCodes.NumericValueOutOfRange, "No se pudo guardar el Stock preparado. El servidor no pudo leer un decimal con la precisión requerida.")]
    [InlineData(ErrorCodes.UnexpectedError, "No se pudo guardar el Stock preparado. El servidor encontró un fallo interno; compruebe el listado antes de reintentar.")]
    [InlineData(ErrorCodes.ServerUnavailable, "La API no pudo comunicarse con la base de datos. Solicite revisar la conexión.")]
    [InlineData(ErrorCodes.DatabaseAccessDenied, "La cuenta del servicio no tiene permiso de escritura en la base de datos.")]
    public void ServerExplanationReachesUserBeforeSecondarySupportReference(string code, string explanation)
    {
        var message = ReferenceMaterialErrors.PreparationMessage(new(code, explanation, "support-123"));
        Assert.StartsWith(explanation + Environment.NewLine, message, StringComparison.Ordinal);
        Assert.EndsWith("Referencia de soporte: support-123.", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("9b8ced9c9082423e9e6140ce93327350")]
    [InlineData("Error código para el soporte: 9b8ced9c9082423e9e6140ce93327350")]
    [InlineData("Referencia de soporte: 9b8ced9c9082423e9e6140ce93327350")]
    [InlineData("Ocurrió un error inesperado. Use el identificador de soporte para solicitar ayuda.")]
    public void MissingOrCodeOnlyLegacyMessagesAlwaysHaveExplanationAndNextStep(string serverMessage)
    {
        var message = ReferenceMaterialErrors.PreparationMessage(new(ErrorCodes.UnexpectedError, serverMessage, "9b8ced9c9082423e9e6140ce93327350"));
        Assert.StartsWith("El servidor encontró un fallo interno", message, StringComparison.Ordinal);
        Assert.Contains("compruebe el listado", message, StringComparison.Ordinal);
        Assert.Contains("Referencia de soporte:", message, StringComparison.Ordinal);
    }
}

using Lims.Contracts.Errors;
using Lims.Desktop.Presentation;

namespace Lims.Desktop.Tests;

public sealed class PreparationErrorTests
{
    [Fact]
    public void IntermediateAndCurveDetailsKeepTheirOperationAndDoNotRepeatDiagnostic()
    {
        const string detail = "Paso: Guardar la Intermedia\nIOException: Cannot read snapshot";
        var error = new ApiError(ErrorCodes.UnexpectedError, "No se pudo guardar la Intermedia.\n" + detail, "hidden-reference", Detail: detail);
        var message = ReferenceMaterialErrors.PreparationMessage(error);
        Assert.Equal(error.Message, message);
        Assert.DoesNotContain("Stock", message, StringComparison.Ordinal);
        var curve = error with { Message = "No se pudo guardar la Curva." };
        Assert.Equal(curve.Message + "\n" + detail, ReferenceMaterialErrors.PreparationMessage(curve));
    }
    [Fact]
    public void UnknownExceptionDetailIsShownEvenWhenFriendlyMessageIsGeneric()
    {
        const string detail = "Paso: Leer el Stock guardado\nIOException: Cannot load stock mapper";
        var message = ReferenceMaterialErrors.PreparationMessage(new(ErrorCodes.UnexpectedError,
            "El servidor encontró un fallo interno.", "hidden-reference", Detail: detail));
        Assert.Contains(detail, message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden-reference", message, StringComparison.Ordinal);
        Assert.DoesNotContain("solicite revisar", message, StringComparison.Ordinal);
    }

    [Fact]
    public void SchemaFailureIsDistinguishedFromUnexpectedFailure()
    {
        var error = new ApiError(ErrorCodes.DatabaseSchemaOutOfDate, "Database details", "schema-check-123");
        var message = ReferenceMaterialErrors.PreparationMessage(error);
        Assert.Contains("actualizar el módulo de Preparaciones", message, StringComparison.Ordinal);
        Assert.DoesNotContain("schema-check-123", message, StringComparison.Ordinal);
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
    public void ServerExplanationReachesUserWithoutSupportReference(string code, string explanation)
    {
        var message = ReferenceMaterialErrors.PreparationMessage(new(code, explanation, "support-123"));
        Assert.Equal(explanation.TrimEnd('.'), message.TrimEnd('.'));
        Assert.DoesNotContain("support-123", message, StringComparison.Ordinal);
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
        Assert.DoesNotContain("Referencia de soporte", message, StringComparison.Ordinal);
        Assert.DoesNotContain("9b8ced9c9082423e9e6140ce93327350", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("No hay volumen suficiente.\nReferencia de soporte: support-123.")]
    [InlineData("No hay volumen suficiente. Referencia de soporte: support-123.")]
    [InlineData("No hay volumen suficiente. Código de soporte: support-123.")]
    public void OlderApiSupportSuffixIsRemovedWithoutLosingExplanation(string explanation)
    {
        Assert.Equal("No hay volumen suficiente.", ReferenceMaterialErrors.PreparationMessage(new(ErrorCodes.ValidationError, explanation, "support-123")));
    }

    [Fact]
    public void SpecificStockVolumeSchemaExplanationIsNotReplacedByGenericUpdateMessage()
    {
        const string explanation = "No se pudo guardar el Stock preparado. La base de datos todavía no permite registrar el volumen utilizado del frasco. El administrador debe aplicar la actualización de Stock por volumen antes de guardar.";
        Assert.Equal(explanation, ReferenceMaterialErrors.PreparationMessage(new(ErrorCodes.DatabaseSchemaOutOfDate, explanation, "support-123")));
    }
}

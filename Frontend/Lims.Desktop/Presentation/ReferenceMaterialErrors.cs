using Lims.Contracts.Errors;

namespace Lims.Desktop.Presentation;

internal static class ReferenceMaterialErrors
{
    private static readonly string[] SupportLabels = ["Referencia de soporte", "ID de soporte", "Error código para el soporte", "Error codigo para el soporte", "Código de soporte", "Codigo de soporte"];
    private static readonly string[] FriendlyFailurePrefixes = ["No se pudo ", "El servidor ", "La API ", "La base de datos ", "El servicio ", "Los componentes ", "Un dato ", "Falta ", "Ocurrió un fallo "];
    public static string PreparationMessage(ApiError? error)
    {
        // The server supplies a credential-redacted diagnostic separately from its friendly message.
        // Do not run it through the legacy whitelist: unfamiliar exceptions are precisely what is needed.
        if (!string.IsNullOrWhiteSpace(error?.Detail))
            return (HasFriendlyFailure(error) ? Explanation(error) : "No se pudo guardar la preparación.") +
                (error.Message.Contains(error.Detail.Trim(), StringComparison.Ordinal) ? string.Empty : "\n" + error.Detail.Trim());
        var message = error?.Code switch
        {
            ErrorCodes.UnexpectedError when !HasExplanation(error) || IsLegacyUnexpectedMessage(Explanation(error)) =>
                "El servidor encontró un fallo interno y no pudo confirmar la operación. Conserve los datos y compruebe el listado antes de reintentar. Si persiste, solicite revisar el servicio de LIMS.",
            ErrorCodes.DatabaseSchemaOutOfDate when !HasFriendlyFailure(error) => "El servidor necesita actualizar el módulo de Preparaciones. La API y la base de datos no tienen las mismas actualizaciones; el administrador debe revisarlas antes de reintentar.",
            ErrorCodes.ServerUnavailable when !HasExplanation(error) => "No se pudo comunicar con el servidor. Compruebe la conexión y vuelva a intentar; si persiste, solicite revisar el servicio de LIMS.",
            ErrorCodes.InvalidSession => "La sesión venció. Inicie sesión nuevamente.",
            ErrorCodes.Forbidden => "No tiene autorización para realizar esta operación.",
            _ => HasExplanation(error) ? Explanation(error) : FallbackMessage(error?.Code),
        };
        return message;
    }

    private static string Explanation(ApiError? error)
    {
        var message = error?.Message?.Trim() ?? string.Empty;
        foreach (var label in SupportLabels)
        {
            var position = message.IndexOf(label, StringComparison.OrdinalIgnoreCase);
            if (position >= 0) message = message[..position].TrimEnd();
        }
        if (!string.IsNullOrWhiteSpace(error?.CorrelationId) && message.Contains(error.CorrelationId, StringComparison.Ordinal))
            message = message.Trim(' ', '.', ':', '\r', '\n') == error.CorrelationId ? string.Empty :
                message.Replace(error.CorrelationId, string.Empty, StringComparison.Ordinal).Trim();
        return message;
    }

    private static bool HasFriendlyFailure(ApiError? error) => FriendlyFailurePrefixes.Any(prefix => Explanation(error).StartsWith(prefix, StringComparison.Ordinal));

    private static bool HasExplanation(ApiError? error)
    {
        var message = Explanation(error);
        if (string.IsNullOrWhiteSpace(message) || message == error?.Code || Guid.TryParse(message, out _)) return false;
        if (error?.Code == ErrorCodes.UnexpectedError && !HasFriendlyFailure(error)) return false;
        return message.Length > 0 && message is not ("Error" or "Referencia de soporte" or "ID de soporte" or
            "Error código para el soporte" or "Error codigo para el soporte" or "Código de soporte" or "Codigo de soporte");
    }

    private static bool IsLegacyUnexpectedMessage(string message) => message.Trim() is
        "Ocurrió un error inesperado. Use el identificador de soporte para solicitar ayuda." or
        "No se pudo completar la operación en el servidor.";

    private static string FallbackMessage(string? code) => code switch
    {
        ErrorCodes.NumericValueOutOfRange => "El servidor no pudo procesar una cantidad con la precisión requerida. Revise las cantidades y unidades; si son correctas, solicite revisar la configuración numérica del servidor.",
        ErrorCodes.DatabaseConstraintViolation => "La base de datos rechazó los datos por una regla de integridad. Actualice el listado y revise los campos y el origen seleccionado antes de reintentar.",
        ErrorCodes.DatabaseAccessDenied => "La cuenta del servicio no tiene permisos suficientes en la base de datos. Solicite al administrador revisar los permisos del servicio.",
        ErrorCodes.DatabaseOperationFailed => "La base de datos no pudo completar la operación. Conserve los datos, compruebe el listado y solicite revisar el servicio de LIMS si persiste.",
        ErrorCodes.Timeout => "Se agotó el tiempo de espera del servidor. No se pudo confirmar el resultado. Conserve los datos y compruebe el listado antes de reintentar esta misma solicitud.",
        ErrorCodes.Conflict or ErrorCodes.InvalidState => "El registro o su origen cambió. Actualice el listado y revise los datos antes de reintentar.",
        ErrorCodes.ValidationError => "El servidor rechazó los datos. Revise los campos obligatorios, las cantidades y las unidades antes de reintentar.",
        _ => "No se pudo confirmar la operación. Conserve los datos y compruebe el listado antes de reintentar. Si persiste, solicite revisar el servicio de LIMS.",
    };

    public static string Message(ApiError? error) => error?.Code switch
    {
        ErrorCodes.Forbidden => "No tiene autorización para realizar esta operación.",
        ErrorCodes.NotFound => "El estándar solicitado ya no existe.",
        ErrorCodes.Conflict => "El estándar cambió. Actualice la lista e intente nuevamente.",
        ErrorCodes.InvalidState => "El estado actual del estándar no permite esta acción. Actualice los datos.",
        ErrorCodes.DatabaseSchemaOutOfDate => "El servicio necesita una actualización. Contacte al administrador.",
        ErrorCodes.ServerUnavailable => "El servidor no está disponible.",
        ErrorCodes.ValidationError => ValidationMessage(error),
        ErrorCodes.NumericValueOutOfRange or ErrorCodes.DatabaseConstraintViolation or ErrorCodes.DatabaseAccessDenied or
            ErrorCodes.DatabaseOperationFailed or ErrorCodes.Timeout or ErrorCodes.UnexpectedError =>
            HasExplanation(error) && !IsLegacyUnexpectedMessage(Explanation(error)) ? Explanation(error) : FallbackMessage(error?.Code),
        _ => "No se pudo completar la operación. Intente nuevamente o contacte al administrador.",
    };

    private static string ValidationMessage(ApiError error)
    {
        var messages = error.ValidationErrors?.Keys.Select(key => key switch
        {
            "methodId" => "El método seleccionado ya no está disponible. Actualice los catálogos e intente nuevamente.",
            "unitId" => "La unidad seleccionada ya no está disponible. Actualice los catálogos e intente nuevamente.",
            "locationId" => "La ubicación seleccionada ya no está disponible. Actualice los catálogos e intente nuevamente.",
            "name" => "Revise el nombre del estándar.",
            "casNumber" => "Revise el formato y dígito de control del CAS.",
            "catalogNumber" => "Revise el número de catálogo.",
            "purityPercent" => "Revise la pureza del estándar.",
            "lot" => "Revise el lote del estándar.",
            "brand" => "Revise la marca del estándar.",
            "manufacturer" => "El fabricante admite hasta 200 caracteres.",
            "certifyingBody" => "El ente que certifica admite hasta 200 caracteres.",
            "accreditationNumber" => "El número de acreditación admite hasta 120 caracteres.",
            "receivedDate" or "expirationDate" => "Revise las fechas de ingreso y expiración.",
            "presentationQuantity" => "Revise la cantidad por unidad.",
            "packageCount" => "Revise el número de unidades.",
            "storageTemperature" => "Revise la temperatura de almacenamiento.",
            "reason" => "Indique un motivo válido para esta acción.",
            _ => "Revise los datos indicados e intente nuevamente.",
        }).Distinct();
        return messages is null || !messages.Any()
            ? "Revise los datos indicados e intente nuevamente."
            : string.Join(" ", messages);
    }
}

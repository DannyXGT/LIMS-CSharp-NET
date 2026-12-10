using Lims.Contracts.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace Lims.Api.Http;

internal static class ApiExceptionHandler
{
    public static async Task HandleAsync(HttpContext context)
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        ApiLog.UnexpectedFailure(
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnhandledException"),
            context.TraceIdentifier,
            exception);
        if (!context.Response.HasStarted)
        {
            var failure = Describe(exception);
            var detail = StockFailureDetail.For(context, exception);
            var message = Operation(context) + " " + failure.Message;
            // Deployed desktop versions read only Message. Do not require a simultaneous
            // client update to see the actual failed rule and original exception.
            if (!string.IsNullOrWhiteSpace(detail)) message += "\n" + detail;
            await ApiErrorWriter.WriteAsync(
                context,
                failure.Status,
                failure.Code,
                message,
                context.RequestAborted,
                detail).ConfigureAwait(false);
        }
    }

    private static (int Status, string Code, string Message) Describe(Exception? exception)
    {
        // PostgreSQL also derives from NpgsqlException. A rejected write is not a lost connection.
        if (FindException<PostgresException>(exception) is { } postgres)
        {
            if (postgres.SqlState == "42703" && (postgres.ColumnName == "source_volume_taken" ||
                postgres.MessageText.Contains("source_volume_taken", StringComparison.Ordinal)))
                return (503, ErrorCodes.DatabaseSchemaOutOfDate,
                    "La base de datos todavía no permite registrar el volumen utilizado del frasco. El administrador debe aplicar la actualización de Stock por volumen antes de guardar.");
            return postgres.SqlState switch
            {
                "42P01" or "42703" or "42883" => (503, ErrorCodes.DatabaseSchemaOutOfDate,
                    "La base de datos no tiene todas las actualizaciones que necesita esta versión de LIMS. El administrador debe actualizar el módulo antes de reintentar."),
                "22003" => (400, ErrorCodes.NumericValueOutOfRange,
                    "Una cantidad o un resultado excede la precisión numérica admitida por la base de datos. Revise las cantidades y unidades; si son correctas, solicite revisar la configuración numérica del servidor."),
                "22001" => (400, ErrorCodes.ValidationError,
                    "Uno de los textos supera la longitud admitida por la base de datos. Revise el nombre, lote, marca y observaciones."),
                "23502" => (400, ErrorCodes.ValidationError,
                    "Falta un dato obligatorio para la base de datos. Complete los campos requeridos; si ya están completos, solicite revisar la compatibilidad entre la API y la base de datos."),
                "23503" => (409, ErrorCodes.DatabaseConstraintViolation,
                    "Uno de los registros relacionados ya no existe o está en uso por otros registros. Actualice los catálogos y compruebe el origen seleccionado antes de reintentar."),
                "23505" => (409, ErrorCodes.DatabaseConstraintViolation,
                    "Ya existe un registro con la misma identificación. Actualice el listado y compruebe si la operación ya se realizó antes de crear otro registro."),
                "23514" => (409, ErrorCodes.DatabaseConstraintViolation, ConstraintMessage(postgres.ConstraintName)),
                "42501" => (503, ErrorCodes.DatabaseAccessDenied,
                    "La cuenta del servicio no tiene permiso para realizar esta operación en la base de datos. El administrador debe revisar los permisos del servicio."),
                "40001" or "40P01" or "55P03" or "57014" => (503, ErrorCodes.ServerUnavailable,
                    "La base de datos no pudo terminar la operación por espera o por otra operación simultánea. Conserve el formulario y reintente esta misma solicitud."),
                _ => (500, ErrorCodes.DatabaseOperationFailed,
                    "La base de datos rechazó la operación. No se pudo confirmar el resultado. Conserve los datos, compruebe el listado y solicite revisar el error del servidor si persiste."),
            };
        }

        if (FindException<OverflowException>(exception) is not null)
            return (500, ErrorCodes.NumericValueOutOfRange,
                "El servidor no pudo leer o calcular un valor numérico con la precisión requerida. Si las cantidades y unidades son correctas, el administrador debe revisar la configuración de decimales de la API y la base de datos.");

        if (FindException<TimeoutException>(exception) is not null)
            return (503, ErrorCodes.Timeout,
                "Se agotó el tiempo de espera del servidor. No se pudo confirmar el resultado. Conserve el formulario, compruebe el listado y reintente esta misma solicitud.");

        if (FindException<NpgsqlException>(exception) is not null)
            return (503, ErrorCodes.ServerUnavailable,
                "La API no pudo comunicarse con la base de datos. El administrador debe revisar la conexión y la disponibilidad de la base de datos antes de reintentar.");

        if (FindException<MissingMethodException>(exception) is not null || FindException<MissingFieldException>(exception) is not null ||
            FindException<TypeLoadException>(exception) is not null || FindException<System.Reflection.ReflectionTypeLoadException>(exception) is not null ||
            FindException<BadImageFormatException>(exception) is not null)
            return (503, ErrorCodes.ServerUnavailable,
                "Los componentes instalados del servicio no son compatibles entre sí. El administrador debe publicar el paquete completo de la misma versión y reiniciar la API.");

        if (FindException<InvalidCastException>(exception) is not null || FindException<FormatException>(exception) is not null)
            return (500, ErrorCodes.UnexpectedError,
                "Un dato del origen o del resultado tiene un formato que el servicio no puede leer. El administrador debe revisar la compatibilidad de los datos con la versión instalada; conserve el formulario y compruebe el listado antes de reintentar.");

        if (FindException<NullReferenceException>(exception) is not null)
            return (500, ErrorCodes.UnexpectedError,
                "El servidor intentó utilizar un dato que no estaba disponible. Se necesita corregir esa lectura en el servicio de LIMS; conserve el formulario y compruebe el listado antes de reintentar.");

        if (FindException<InvalidOperationException>(exception) is { } operation)
        {
            if (operation.Message is "Sequence contains no elements" or "Sequence contains no elements." or
                "Sequence contains no matching element" or "Sequence contains no matching element.")
                return (500, ErrorCodes.UnexpectedError,
                    "El servidor esperaba un registro necesario para completar la operación y no lo encontró. Actualice el listado; si persiste, se debe revisar el registro y sus relaciones en el servicio de LIMS.");
            if (operation.Message is "Sequence contains more than one element" or "Sequence contains more than one element." or
                "Sequence contains more than one matching element" or "Sequence contains more than one matching element.")
                return (500, ErrorCodes.UnexpectedError,
                    "El servidor encontró varios registros donde esperaba uno. Se deben revisar las relaciones y los movimientos de la preparación antes de volver a guardarla.");
            if (operation.Message is "Nullable object must have a value" or "Nullable object must have a value.")
                return (500, ErrorCodes.UnexpectedError,
                    "El servidor intentó leer un valor obligatorio que no estaba disponible. Se necesita corregir la lectura de ese registro en el servicio de LIMS; conserve el formulario y compruebe el listado antes de reintentar.");
        }

        return (500, ErrorCodes.UnexpectedError,
            "El servidor encontró un fallo interno y no pudo confirmar el resultado. Conserve los datos y compruebe el listado antes de reintentar. Si persiste, solicite revisar el servicio de LIMS.");
    }

    private static string ConstraintMessage(string? constraint) => constraint switch
    {
        "ck_reference_preparations_dates" => "La base de datos rechazó las fechas de la preparación o su orden de auditoría. El administrador debe revisar las reglas de fechas y las actualizaciones del módulo; conserve las fechas reales del registro.",
        "ck_reference_preparations_quantities" => "La base de datos rechazó las cantidades de la preparación. Revise que concentración, peso y volumen sean positivos y que el consumo no supere el saldo del origen.",
        "ck_reference_preparations_purity" => "La pureza del estándar de origen debe ser mayor que cero y no superar el 100 %. Revise el estándar seleccionado.",
        "ck_reference_preparations_units" => "La base de datos rechazó las unidades de la preparación. Revise las unidades de concentración, peso y volumen.",
        "ck_reference_material_movements_balance" => "El consumo no coincide con el saldo disponible del origen. Actualice el origen y recalcule antes de reintentar.",
        _ => "Los datos no cumplen una regla de integridad de la base de datos. Revise los campos requeridos; si son correctos, el administrador debe revisar las reglas y actualizaciones del módulo.",
    };

    private static string Operation(HttpContext context)
    {
        var path = context.Request.Path;
        var preparation = path.StartsWithSegments("/api/reference-materials/preparations/stock/commercial") ? "el Stock comercial" :
            path.StartsWithSegments("/api/reference-materials/preparations/stock") ? "el Stock preparado" :
            path.StartsWithSegments("/api/reference-materials/preparations/intermediate/commercial") ? "la Intermedia comercial" :
            path.StartsWithSegments("/api/reference-materials/preparations/intermediate") ? "la Intermedia" :
            path.StartsWithSegments("/api/reference-materials/preparations/curve") ? "la Curva" :
            path.StartsWithSegments("/api/reference-materials/preparations/aqs") ? "la preparación AQS" : null;
        if (preparation is null) return "No se pudo completar la operación solicitada.";
        var action = HttpMethods.IsGet(context.Request.Method) ? "consultar" :
            path.Value?.EndsWith("/preview", StringComparison.OrdinalIgnoreCase) == true ? "calcular" : "guardar";
        return $"No se pudo {action} {preparation}.";
    }

    private static TException? FindException<TException>(Exception? exception)
        where TException : Exception
    {
        while (exception is not null)
        {
            if (exception is TException match)
            {
                return match;
            }

            exception = exception.InnerException;
        }

        return null;
    }
}

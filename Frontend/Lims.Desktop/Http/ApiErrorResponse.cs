using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lims.Contracts.Errors;

namespace Lims.Desktop.Http;

internal static class ApiErrorResponse
{
    public static async Task<ApiError> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken,
        string? missingRouteMessage = null)
    {
        ApiError? error = null;
        try { error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken).ConfigureAwait(false); }
        catch (JsonException) { }
        var fallback = response.StatusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => (ErrorCodes.ValidationError,
                "El servidor rechazó los datos enviados. Revise los campos obligatorios, las cantidades y las unidades antes de reintentar."),
            HttpStatusCode.Unauthorized => (ErrorCodes.InvalidSession, "La sesión venció. Inicie sesión nuevamente."),
            HttpStatusCode.Forbidden => (ErrorCodes.Forbidden, "No tiene autorización para realizar esta operación."),
            HttpStatusCode.NotFound => (ErrorCodes.NotFound, missingRouteMessage ??
                "El servidor no reconoce esta operación o el registro ya no existe. Actualice el listado; si persiste, solicite revisar la versión de la API."),
            HttpStatusCode.Conflict => (ErrorCodes.Conflict, "El registro cambió o ya existe. Actualice el listado antes de reintentar."),
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => (ErrorCodes.Timeout,
                "Se agotó el tiempo de espera del servidor. No se pudo confirmar el resultado. Conserve los datos y compruebe el listado antes de reintentar esta misma solicitud."),
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable => (ErrorCodes.ServerUnavailable,
                "El servicio de LIMS no está disponible o no pudo comunicarse con sus dependencias. Conserve los datos y solicite revisar la disponibilidad del servidor."),
            _ => (ErrorCodes.UnexpectedError,
                "El servidor devolvió un error sin una explicación válida. No se pudo confirmar la operación. Conserve los datos, compruebe el listado y solicite revisar el servicio de LIMS si persiste."),
        };
        return new ApiError(string.IsNullOrWhiteSpace(error?.Code) ? fallback.Item1 : error.Code,
            string.IsNullOrWhiteSpace(error?.Message) ? fallback.Item2 : error.Message,
            string.IsNullOrWhiteSpace(error?.CorrelationId) ? CorrelationId(response) : error.CorrelationId,
            error?.ValidationErrors, error?.Detail);
    }

    public static ApiError InvalidResponse(HttpResponseMessage response) => new(ErrorCodes.UnexpectedError,
        "El servidor devolvió una respuesta que LIMS no pudo interpretar. No se pudo confirmar la operación. Reintente esta misma solicitud.", CorrelationId(response));

    private static string CorrelationId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-Correlation-ID", out var values) ? values.FirstOrDefault() ?? "" : "";
}

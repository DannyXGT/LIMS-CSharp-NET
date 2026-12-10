using System.Diagnostics;
using System.Text.RegularExpressions;
using Npgsql;

namespace Lims.Api.Http;

internal static partial class StockFailureDetail
{
    internal const string AuthorizedSave = "Lims.Stock.AuthorizedSave";
    internal const string StageKey = "Lims.Stock.Stage";

    public static string? For(HttpContext context, Exception? exception)
    {
        if (context.Items[AuthorizedSave] is not true || context.User.Identity?.IsAuthenticated != true || exception is null)
            return null;

        var exceptions = Exceptions(exception).Take(8).ToArray();
        var stage = exceptions.Select(e => e.Data[StageKey] as string).FirstOrDefault(s => s is not null)
            ?? context.Items[StageKey] as string ?? "Validar y preparar la solicitud de Stock";
        var lines = new List<string> { "Paso: " + Redact(stage) };
        foreach (var failure in exceptions)
        {
            // MessageText omits PostgreSQL Detail, which can contain an entire rejected row.
            lines.Add(failure.GetType().Name + ": " + Redact(failure is PostgresException pg ? pg.MessageText : failure.Message));
            if (failure is PostgresException postgres)
            {
                lines.Add("SQLSTATE: " + postgres.SqlState);
                if (!string.IsNullOrWhiteSpace(postgres.TableName)) lines.Add("Tabla: " + Redact(postgres.TableName));
                if (!string.IsNullOrWhiteSpace(postgres.ColumnName)) lines.Add("Columna: " + Redact(postgres.ColumnName));
                if (!string.IsNullOrWhiteSpace(postgres.ConstraintName)) lines.Add("Regla: " + Redact(postgres.ConstraintName));
            }
            var location = new StackTrace(failure, false).GetFrames()
                .Select(frame => frame.GetMethod())
                .FirstOrDefault(method => method?.DeclaringType?.Namespace?.StartsWith("Lims.", StringComparison.Ordinal) == true);
            if (location is not null) lines.Add("Método: " + location.DeclaringType?.FullName + "." + location.Name);
        }
        return string.Join('\n', lines);
    }

    private static IEnumerable<Exception> Exceptions(Exception exception)
    {
        yield return exception;
        IEnumerable<Exception> children = exception is AggregateException aggregate ? aggregate.InnerExceptions :
            exception.InnerException is { } inner ? [inner] : Array.Empty<Exception>();
        foreach (var child in children)
            foreach (var nested in Exceptions(child)) yield return nested;
    }

    private static string Redact(string value)
    {
        var result = Credential().Replace(value, "$1=[oculto]");
        result = Bearer().Replace(result, "Bearer [oculto]");
        result = Jwt().Replace(result, "[token oculto]");
        result = UriCredentials().Replace(result, "$1[oculto]@");
        return result.Length > 1200 ? result[..1200] + "…" : result;
    }

    [GeneratedRegex("(?i)\\b(password|pwd|passphrase|signingkey|clientsecret|client_secret|access_token|refresh_token|token|api[_-]?key|user\\s*id|username|uid)[\"']?\\s*[=:]\\s*(?:\"[^\"]*\"|'[^']*'|[^;\\r\\n,]+)")]
    private static partial Regex Credential();
    [GeneratedRegex("(?i)\\bBearer\\s+[^\\s,;]+")]
    private static partial Regex Bearer();
    [GeneratedRegex("\\beyJ[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+")]
    private static partial Regex Jwt();
    [GeneratedRegex("(://)[^\\s/@]+:[^\\s/@]+@")]
    private static partial Regex UriCredentials();
}

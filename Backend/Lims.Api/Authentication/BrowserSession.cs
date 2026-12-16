using Lims.Contracts.Authentication;

namespace Lims.Api.Authentication;

// Browser transport for the existing LIMS sessions, refresh rotation and revocation.
// The tab key is public correlation data; the authentication secret is HttpOnly.
internal static class BrowserSession
{
    internal const string Header = "X-Lims-Web-Session";
    internal static bool Requested(HttpContext context) => context.Request.Headers.ContainsKey(Header);
    internal static bool ValidRequest(HttpContext context)
    {
        var request = context.Request;
        if (request.Headers[Header].Count != 1 || !Guid.TryParseExact(request.Headers[Header].ToString(), "D", out var tab) || tab == Guid.Empty)
            return false;
        var origin = $"{request.Scheme}://{request.Host}";
        if (!request.IsHttps && origin != "http://10.226.248.191:8080" && !request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) && request.Host.Host != "127.0.0.1")
            return false;
        // Custom header + exact Origin protects cookie refresh/login from CSRF.
        // CLI/native requests do not opt into this cookie transport.
        if (request.Headers.Origin.Count > 0 && !string.Equals(request.Headers.Origin, origin, StringComparison.OrdinalIgnoreCase))
            return false;
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        return site.Length == 0 || site == "same-origin" || site == "none";
    }
    private static string CookieName(HttpContext context) => "lims.programming." + Guid.Parse(context.Request.Headers[Header].ToString()).ToString("N");
    private static CookieOptions Options(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        IsEssential = true
    };
    internal static string? Read(HttpContext context) => context.Request.Cookies[CookieName(context)];
    internal static void Clear(HttpContext context) => context.Response.Cookies.Delete(CookieName(context), Options(context));
    internal static IResult Response(HttpContext context, AuthenticationResponse response)
    {
        if (!Requested(context)) return Results.Ok(response);
        var options = Options(context);
        options.Expires = response.RefreshTokenExpiresAt;
        context.Response.Cookies.Append(CookieName(context), response.RefreshToken, options);
        // Never expose the browser refresh token to JavaScript or URL parameters.
        return Results.Ok(new { response.AccessToken, response.AccessTokenExpiresAt, response.RefreshTokenExpiresAt, response.Profile });
    }
}

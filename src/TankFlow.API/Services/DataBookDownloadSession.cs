using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace TankFlow.API.Services;

internal static class DataBookDownloadSession
{
    private const string Name = "TankFlow.DataBook";
    private const string Path = "/api/databook-documents";

    public static bool IsZipRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) || !request.Path.StartsWithSegments(Path, out var rest))
            return false;
        var parts = rest.Value?.Split('/');
        return parts is [ "", var order, var suffix ] && Guid.TryParse(order, out _) &&
            suffix.Equals("zip", StringComparison.OrdinalIgnoreCase);
    }

    public static void Issue(HttpContext context, IDataProtector protector, string sessionToken)
    {
        // HTTP is only supported for the local Windows app.
        if (!IsSupported(context.Request)) return;
        context.Response.Cookies.Append(Name, protector.Protect(sessionToken), Options(context.Request));
    }

    public static void Clear(HttpContext context) =>
        context.Response.Cookies.Delete(Name, Options(context.Request));

    public static string? Read(HttpRequest request, IDataProtector protector)
    {
        if (!IsSupported(request) || !IsZipRequest(request) ||
            request.Headers["Sec-Fetch-Site"].FirstOrDefault() is "same-site" or "cross-site" ||
            !request.Cookies.TryGetValue(Name, out var value))
            return null;
        try { return protector.Unprotect(value); }
        catch (CryptographicException) { return null; }
    }

    private static bool IsSupported(HttpRequest request) => request.IsHttps || request.Host.Host == "127.0.0.1";

    private static CookieOptions Options(HttpRequest request) => new()
    {
        Path = Path,
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = request.IsHttps
    };
}

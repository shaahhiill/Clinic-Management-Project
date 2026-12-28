using System.Net;
using System.Net.Sockets;

namespace Clinic.Web.Security;

public static class RequestProtection
{
    /// <summary>Another website cannot add this header without a CORS check that this application never grants.
    /// Together with the SameSite=Strict cookie it stops cross-site request forgery.</summary>
    public const string RequestHeader = "X-Clinic-Request";

    /// <summary>The one fixed style block Astryx adds for menu movement. If an Astryx upgrade changes it,
    /// the browser console reports the new hash and the end-to-end tests fail.</summary>
    private const string AstryxStyles = "'sha256-MnwGIBrRXVQHgpLhAt8k0XQB8sY3iNsE7GsoIbc1iaw='";

    /// <summary>Who a request limit applies to. One connection usually has a whole /64 of IPv6 addresses, so those count as one.</summary>
    public static string Network(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily is AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes(), 0, 8) : address.ToString();
    }

    public static void UseRequestProtection(this WebApplication app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data:; style-src 'self' " + AstryxStyles + "; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

        if (context.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
            var method = context.Request.Method;
            var isSafe = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
            if (!isSafe && !context.Request.Headers.ContainsKey(RequestHeader))
            {
                await Results.Problem("The request did not come from the application.",
                    statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
                return;
            }
        }
        await next();
    });
}

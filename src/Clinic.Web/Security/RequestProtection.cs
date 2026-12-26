namespace Clinic.Web.Security;

public static class RequestProtection
{
    /// <summary>Another website cannot add this header without a CORS check that this application never grants.
    /// Together with the SameSite=Strict cookie it stops cross-site request forgery.</summary>
    public const string RequestHeader = "X-Clinic-Request";

    public static void UseRequestProtection(this WebApplication app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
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

using System.Security.Claims;
using System.Text.Encodings.Web;
using Clinic.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Clinic.Web.Security;

/// <summary>Turns the session cookie into the current user. The database is checked on every request,
/// so revoking a session or deactivating a user takes effect immediately.</summary>
public sealed class SessionAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    Sessions sessions, CurrentUser current, ClinicDb db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";

    /// <summary>Marks a request the screen makes by itself. It must not keep an unattended session alive.</summary>
    public const string BackgroundHeader = "X-Clinic-Background";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(Sessions.CookieName, out var cookie)) return AuthenticateResult.NoResult();
        if (await sessions.FindAsync(cookie, !Request.Headers.ContainsKey(BackgroundHeader), Context.RequestAborted) is not var (session, user))
            return AuthenticateResult.Fail("The session has ended.");

        current.Set(session, user.Role, await db.Settings.AsNoTracking().SingleAsync(Context.RequestAborted));
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

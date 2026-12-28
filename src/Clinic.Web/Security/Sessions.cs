using System.Security.Cryptography;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Security;

public sealed class Sessions(ClinicDb db, TimeProvider clock, IHttpContextAccessor http)
{
    /// <summary>The __Host- prefix makes browsers insist on Secure, path "/" and no domain.</summary>
    public const string CookieName = "__Host-clinic";

    /// <summary>Activity is written at most this often, so reading a page does not cost a write per request.</summary>
    private static readonly TimeSpan ActivityStep = TimeSpan.FromSeconds(30);

    /// <summary>Adds a session. The caller saves changes, so the audit event is in the same transaction.</summary>
    public UserSession Start(User user, SessionStage stage, bool hasConfirmed = false, bool isDemo = false)
    {
        var token = RandomNumberGenerator.GetBytes(32);
        var now = clock.GetUtcNow();
        var session = new UserSession
        {
            UserId = user.Id, TokenHash = SHA256.HashData(token), CreatedAt = now, LastActiveAt = now, Stage = stage,
            SecurityStamp = user.SecurityStamp!, ConfirmedAt = hasConfirmed ? now : null, IsDemo = isDemo,
        };
        db.Sessions.Add(session);
        http.HttpContext!.Response.Cookies.Append(CookieName, Convert.ToHexString(token), Options());
        return session;
    }

    public async Task<(UserSession Session, User User)?> FindAsync(string? cookie, bool isActivity, CancellationToken ct)
    {
        if (cookie is not { Length: 64 } || !cookie.All(char.IsAsciiHexDigit)) return null;
        var hash = SHA256.HashData(Convert.FromHexString(cookie));

        var found = await (from s in db.Sessions
                           join u in db.Users on s.UserId equals u.Id
                           where s.TokenHash == hash
                           select new { s, u }).AsNoTracking().SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (found is null || !found.u.IsActive || !found.s.IsUsable(now) || found.s.SecurityStamp != found.u.SecurityStamp) return null;
        // Checked on every request as well as at sign-in, because someone can become an administrator in between.
        if (found.s.Stage is SessionStage.Active && PermissionMatrix.RequiresAuthenticator(found.u.Role) && !found.u.TwoFactorEnabled) return null;

        if (isActivity && now - found.s.LastActiveAt > ActivityStep)
        {
            await db.Sessions.Where(x => x.Id == found.s.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActiveAt, now), ct);
        }
        return (found.s, found.u);
    }

    public Task<int> RevokeAsync(Guid sessionId, CancellationToken ct) => RevokeAsync(db.Sessions.Where(x => x.Id == sessionId), ct);

    public Task<int> RevokeAllAsync(Guid userId, CancellationToken ct) => RevokeAsync(db.Sessions.Where(x => x.UserId == userId), ct);

    /// <summary>Ends sign-ins that are still waiting for a code. Sessions that are already open stay.</summary>
    public Task<int> RevokeUnfinishedAsync(Guid userId, CancellationToken ct) =>
        RevokeAsync(db.Sessions.Where(x => x.UserId == userId && x.Stage == SessionStage.NeedsCode), ct);

    /// <summary>Counts a password or code asked for inside a session, before it is checked. Too many wrong ones end the session.</summary>
    public async Task<bool> TakeCheckAsync(Guid sessionId) =>
        await db.Sessions.Where(x => x.Id == sessionId && x.FailedChecks < Attempts.Most).ExecuteUpdateAsync(x => x.SetProperty(s => s.FailedChecks, s => s.FailedChecks + 1)) > 0;

    public Task<int> RevokeIfTooManyChecksAsync(Guid sessionId) =>
        RevokeAsync(db.Sessions.Where(x => x.Id == sessionId && x.FailedChecks >= Attempts.Most), CancellationToken.None);

    public Task PassedCheckAsync(Guid sessionId, string stamp, bool hasConfirmed)
    {
        var now = clock.GetUtcNow();
        return db.Sessions.Where(x => x.Id == sessionId).ExecuteUpdateAsync(x => x.SetProperty(s => s.FailedChecks, 0).SetProperty(s => s.SecurityStamp, stamp)
            .SetProperty(s => s.ConfirmedAt, s => hasConfirmed ? now : s.ConfirmedAt));
    }

    public void ClearCookie() => http.HttpContext!.Response.Cookies.Delete(CookieName, Options());

    private Task<int> RevokeAsync(IQueryable<UserSession> sessions, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return sessions.Where(x => x.RevokedAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, now), ct);
    }

    private static CookieOptions Options() =>
        new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };
}

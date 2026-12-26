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
    public UserSession Start(Guid userId, SessionStage stage)
    {
        var token = RandomNumberGenerator.GetBytes(32);
        var now = clock.GetUtcNow();
        var session = new UserSession
        {
            UserId = userId, TokenHash = SHA256.HashData(token), CreatedAt = now, LastActiveAt = now, Stage = stage,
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
        if (found is null || !found.u.IsActive || !found.s.IsUsable(now)) return null;

        if (isActivity && now - found.s.LastActiveAt > ActivityStep)
        {
            await db.Sessions.Where(x => x.Id == found.s.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActiveAt, now), ct);
        }
        return (found.s, found.u);
    }

    public Task<int> RevokeAsync(Guid sessionId, CancellationToken ct) => RevokeAsync(db.Sessions.Where(x => x.Id == sessionId), ct);

    public Task<int> RevokeAllAsync(Guid userId, CancellationToken ct) => RevokeAsync(db.Sessions.Where(x => x.UserId == userId), ct);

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

using System.Security.Cryptography;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Security;

/// <summary>Limits guessing. Every try is counted before the password or code is looked at, in one database step, so tries sent
/// together cannot slip past the limit. A browser that this person has signed in with before has a count of its own.
/// So a stranger who only knows the email address cannot keep the owner out.</summary>
public sealed class Attempts(ClinicDb db, TimeProvider clock, IHttpContextAccessor http)
{
    public const string CookieName = "__Host-clinic-device";
    public const int Most = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);

    /// <returns>False while there have been too many. The answer to the user must not say so.</returns>
    public async Task<bool> TakePasswordAsync(Guid userId)
    {
        var (now, until, device) = (clock.GetUtcNow(), clock.GetUtcNow() + Pause, Device());
        // After a pause the count starts again.
        var known = await db.KnownDevices.Where(d => d.UserId == userId && d.TokenHash == device && (d.LockedUntil == null || d.LockedUntil <= now))
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.LockedUntil, d => d.LockedUntil == null && d.FailedCount + 1 >= Most ? until : null)
                .SetProperty(d => d.FailedCount, d => d.LockedUntil == null ? d.FailedCount + 1 : 1));
        if (known > 0) return true;
        if (await db.KnownDevices.AnyAsync(d => d.UserId == userId && d.TokenHash == device)) return false;
        return await db.Users.Where(u => u.Id == userId && (u.LockoutEnd == null || u.LockoutEnd <= now))
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.LockoutEnd, u => u.LockoutEnd == null && u.AccessFailedCount + 1 >= Most ? until : null)
                .SetProperty(u => u.AccessFailedCount, u => u.LockoutEnd == null ? u.AccessFailedCount + 1 : 1)) > 0;
    }

    /// <summary>The password was right.</summary>
    public async Task ClearPasswordAsync(Guid userId)
    {
        var device = Device();
        if (await db.KnownDevices.Where(d => d.UserId == userId && d.TokenHash == device)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.FailedCount, 0).SetProperty(d => d.LockedUntil, (DateTimeOffset?)null)) == 0)
            await db.Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(x => x.SetProperty(u => u.AccessFailedCount, 0).SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null));
    }

    /// <summary>Codes have a count of their own, because only someone who knows the password gets this far.</summary>
    public async Task<bool> TakeCodeAsync(Guid userId)
    {
        var (now, until) = (clock.GetUtcNow(), clock.GetUtcNow() + Pause);
        return await db.Users.Where(u => u.Id == userId && (u.CodeLockedUntil == null || u.CodeLockedUntil <= now))
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.CodeLockedUntil, u => u.CodeLockedUntil == null && u.CodeFailedCount + 1 >= Most ? until : null)
                .SetProperty(u => u.CodeFailedCount, u => u.CodeLockedUntil == null ? u.CodeFailedCount + 1 : 1)) > 0;
    }

    public Task ClearCodeAsync(Guid userId) => db.Users.Where(u => u.Id == userId)
        .ExecuteUpdateAsync(x => x.SetProperty(u => u.CodeFailedCount, 0).SetProperty(u => u.CodeLockedUntil, (DateTimeOffset?)null));

    public Task<bool> IsPausedAsync(Guid userId)
    {
        var (now, device) = (clock.GetUtcNow(), Device());
        return db.Users.AnyAsync(u => u.Id == userId && (u.LockoutEnd > now || u.CodeLockedUntil > now
            || db.KnownDevices.Any(d => d.UserId == userId && d.TokenHash == device && d.LockedUntil > now)));
    }

    /// <summary>Called after a complete sign-in. Several people may share one browser, and each has a row for it.</summary>
    public async Task RememberDeviceAsync(Guid userId)
    {
        var (request, response) = (http.HttpContext!.Request, http.HttpContext.Response);
        if (request.Cookies[CookieName] is not { Length: 64 } token || !token.All(char.IsAsciiHexDigit))
        {
            token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true, MaxAge = TimeSpan.FromDays(365),
            });
        }
        var (id, hash, now) = (Guid.NewGuid(), Hash(token), clock.GetUtcNow());
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO known_device (id, user_id, token_hash, failed_count, created_at) VALUES ({id}, {userId}, {hash}, 0, {now}) ON CONFLICT (user_id, token_hash) DO NOTHING");
    }

    private byte[] Device() => http.HttpContext!.Request.Cookies[CookieName] is { Length: 64 } token && token.All(char.IsAsciiHexDigit) ? Hash(token) : [];

    private static byte[] Hash(string token) => SHA256.HashData(Convert.FromHexString(token));
}

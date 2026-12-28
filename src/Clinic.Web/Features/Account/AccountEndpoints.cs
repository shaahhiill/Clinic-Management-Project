using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace Clinic.Web.Features.Account;

public sealed record SignInRequest(
    [property: Required, EmailAddress, MaxLength(254)] string Email,
    [property: Required, MaxLength(128)] string Password);

public sealed record CodeRequest([property: Required, MaxLength(32)] string Code);

public sealed record ForgotPasswordRequest([property: Required, EmailAddress, MaxLength(254)] string Email);

public sealed record ResetPasswordRequest(
    Guid UserId,
    [property: Required, MaxLength(2048)] string Token,
    [property: Required, StringLength(128, MinimumLength = 12, ErrorMessage = "Use between 12 and 128 characters.")] string NewPassword);

public sealed record ChangePasswordRequest(
    [property: Required, MaxLength(128)] string CurrentPassword,
    [property: Required, StringLength(128, MinimumLength = 12, ErrorMessage = "Use between 12 and 128 characters.")] string NewPassword);

public sealed record StageResponse(SessionStage Stage);

/// <param name="Stage">Null when nobody is signed in.</param>
public sealed record SessionResponse(
    SessionStage? Stage, string? DisplayName, Role? Role, IReadOnlyList<Permission> Permissions, int IdleSeconds,
    bool HasAuthenticator, IReadOnlyList<SiteName> Sites, string OrganisationName, int EmergencyHours);

public sealed record SiteName(Guid Id, string Name);

public sealed record AuthenticatorSetup(string Key, string QrCode);

public sealed record RecoveryCodes(IReadOnlyList<string> Codes);

public static class AccountEndpoints
{
    public const string RateLimit = "account";
    private const string Issuer = "Clinic";

    public static void MapAccount(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Account");

        auth.MapGet("/session", GetSession).AllowAnonymous();
        auth.MapPost("/sign-in", SignIn).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/code", EnterCode).RequiresStage(SessionStage.NeedsCode).RequireRateLimiting(RateLimit);
        auth.MapPost("/sign-out", SignOut)
            .RequiresStage(SessionStage.Active, SessionStage.NeedsCode, SessionStage.NeedsAuthenticatorSetup);
        auth.MapPost("/keep-alive", () => TypedResults.NoContent()).RequiresStage(SessionStage.Active);

        auth.MapPost("/authenticator", BeginSetup).RequiresStage(SessionStage.Active, SessionStage.NeedsAuthenticatorSetup);
        auth.MapPost("/authenticator/confirm", ConfirmSetup)
            .RequiresStage(SessionStage.Active, SessionStage.NeedsAuthenticatorSetup).RequireRateLimiting(RateLimit);

        auth.MapPost("/forgot-password", (ForgotPasswordRequest request, PasswordResetQueue queue) =>
        {
            queue.Request(request.Email);
            return TypedResults.Accepted((string?)null);
        }).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/reset-password", ResetPassword).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/change-password", ChangePassword).RequiresStage(SessionStage.Active).RequireRateLimiting(RateLimit);
    }

    private static async Task<Ok<SessionResponse>> GetSession(CurrentUser current, ClinicDb db, CancellationToken ct)
    {
        var idle = (int)UserSession.IdleLimit.TotalSeconds;
        if (current is not { UserId: { } id, Role: { } role, Stage: { } stage })
            return TypedResults.Ok(new SessionResponse(null, null, null, [], idle, false, [], await db.Settings.Select(s => s.OrganisationName).SingleAsync(ct), 0));
        if (stage is not SessionStage.Active)
            return TypedResults.Ok(new SessionResponse(stage, null, null, [], idle, false, [], current.Settings.OrganisationName, 0));

        var user = await db.Users.Where(x => x.Id == id).Select(x => new { x.DisplayName, x.TwoFactorEnabled }).SingleAsync(ct);
        var sites = await db.SitesFor(current).Where(s => s.IsActive).OrderBy(s => s.Name)
            .Select(s => new SiteName(s.Id, s.Name)).ToListAsync(ct);
        return TypedResults.Ok(new SessionResponse(
            stage, user.DisplayName, role, [.. PermissionMatrix.For(role).Order()], idle, user.TwoFactorEnabled, sites, current.Settings.OrganisationName, current.Settings.EmergencyHours));
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> SignIn(
        SignInRequest request, UserManager<User> users, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            // Spend the same time as a real check, so timing does not reveal which emails exist.
            users.PasswordHasher.HashPassword(null!, request.Password);
            db.Audit(AuditActions.SignInFailed);
            await db.SaveChangesAsync(ct);
            return Refused();
        }

        var locked = await users.IsLockedOutAsync(user);
        var correct = await users.CheckPasswordAsync(user, request.Password);
        if (locked || !correct || !user.IsActive)
        {
            if (!locked && !correct) await users.AccessFailedAsync(user);
            var action = !locked && await users.IsLockedOutAsync(user) ? AuditActions.LockedOut : AuditActions.SignInFailed;
            db.Audit(action, nameof(User), user.Id, userId: user.Id, role: user.Role);
            await db.SaveChangesAsync(ct);
            return Refused();
        }

        var stage = user.TwoFactorEnabled ? SessionStage.NeedsCode
            : PermissionMatrix.RequiresAuthenticator(user.Role) ? SessionStage.NeedsAuthenticatorSetup
            : SessionStage.Active;
        // While a code is still needed the failure count stays, so knowing the password does not reset code guessing.
        if (stage is not SessionStage.NeedsCode) await users.ResetAccessFailedCountAsync(user);

        await StartSession(user, stage, sessions, db, ct);
        return TypedResults.Ok(new StageResponse(stage));

        static ProblemHttpResult Refused() => TypedResults.Problem(
            "The email or password is incorrect, or the account is temporarily locked.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> EnterCode(
        CodeRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        var code = request.Code.Replace(" ", "", StringComparison.Ordinal);

        var accepted = !await users.IsLockedOutAsync(user)
            && (await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code)
                || (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded);
        if (!accepted)
        {
            await users.AccessFailedAsync(user);
            db.Audit(AuditActions.AuthenticatorFailed, nameof(User), user.Id);
            await db.SaveChangesAsync(ct);
            if (await users.IsLockedOutAsync(user)) await sessions.RevokeAllAsync(user.Id, ct);
            return TypedResults.Problem("That code is not correct. Check the app and try again.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        await users.ResetAccessFailedCountAsync(user);
        await sessions.RevokeAsync(current.SessionId!.Value, ct);
        await StartSession(user, SessionStage.Active, sessions, db, ct);
        return TypedResults.Ok(new StageResponse(SessionStage.Active));
    }

    private static async Task<NoContent> SignOut(CurrentUser current, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        db.Audit(AuditActions.SignedOut);
        await db.SaveChangesAsync(ct);
        await sessions.RevokeAsync(current.SessionId!.Value, ct);
        sessions.ClearCookie();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<AuthenticatorSetup>, ProblemHttpResult>> BeginSetup(
        CurrentUser current, UserManager<User> users)
    {
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        // Replacing a working authenticator from an open session would let a passer-by take over the account.
        if (user.TwoFactorEnabled)
            return TypedResults.Problem("An authenticator app is already set up. Ask an administrator to reset it.",
                statusCode: StatusCodes.Status409Conflict);

        await users.ResetAuthenticatorKeyAsync(user);
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        var uri = $"otpauth://totp/{Issuer}:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer={Issuer}&digits=6";
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return TypedResults.Ok(new AuthenticatorSetup(key, $"data:image/png;base64,{Convert.ToBase64String(png.GetGraphic(6))}"));
    }

    private static async Task<Results<Ok<RecoveryCodes>, ProblemHttpResult>> ConfirmSetup(
        CodeRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        var code = request.Code.Replace(" ", "", StringComparison.Ordinal);
        if (user.TwoFactorEnabled
            || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
        {
            return TypedResults.Problem("That code is not correct. Check the app and try again.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        db.Audit(AuditActions.AuthenticatorEnabled, nameof(User), user.Id);
        await sessions.RevokeAllAsync(user.Id, ct);
        await StartSession(user, SessionStage.Active, sessions, db, ct);
        return TypedResults.Ok(new RecoveryCodes([.. codes!]));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ResetPassword(
        ResetPasswordRequest request, UserManager<User> users, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        var result = user is { IsActive: true }
            ? await users.ResetPasswordAsync(user, request.Token, request.NewPassword) : null;
        if (result is not { Succeeded: true })
            return TypedResults.Problem("This link has expired or was already used. Ask for a new one.",
                statusCode: StatusCodes.Status400BadRequest);

        db.Audit(AuditActions.PasswordChanged, nameof(User), user!.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync(ct);
        await sessions.RevokeAllAsync(user.Id, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ChangePassword(
        ChangePasswordRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db,
        CancellationToken ct)
    {
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return TypedResults.Problem("Your current password is not correct.", statusCode: StatusCodes.Status400BadRequest);

        db.Audit(AuditActions.PasswordChanged, nameof(User), user.Id);
        await sessions.RevokeAllAsync(user.Id, ct);
        await StartSession(user, SessionStage.Active, sessions, db, ct);
        return TypedResults.NoContent();
    }

    private static async Task StartSession(User user, SessionStage stage, Sessions sessions, ClinicDb db, CancellationToken ct)
    {
        sessions.Start(user.Id, stage);
        if (stage is SessionStage.Active) db.Audit(AuditActions.SignedIn, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync(ct);
    }
}

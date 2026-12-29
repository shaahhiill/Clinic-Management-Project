using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;
using Clinic.Web.Features.Ai;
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

/// <param name="Password">The current password. Needed unless this is part of signing in, which has just asked for it.</param>
public sealed record AuthenticatorRequest([property: MaxLength(128)] string? Password);

public sealed record ChangeEmailRequest(
    [property: Required(ErrorMessage = "Enter an email."), EmailAddress(ErrorMessage = "Enter a full email address."), MaxLength(254)] string Email,
    [property: Required, MaxLength(128)] string CurrentPassword);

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
/// <param name="IsDemo">Nothing can be saved in this session.</param>
/// <param name="OffersDemo">Visitors may look around without an account.</param>
public sealed record SessionResponse(
    SessionStage? Stage, string? DisplayName, Role? Role, IReadOnlyList<Permission> Permissions, int IdleSeconds,
    bool HasAuthenticator, string? Email, IReadOnlyList<SiteName> Sites, string OrganisationName, int EmergencyHours, bool IsDemo, bool OffersDemo);

public sealed record SiteName(Guid Id, string Name);

public sealed record AuthenticatorSetup(string Key, string QrCode);

public sealed record RecoveryCodes(IReadOnlyList<string> Codes);

/// <summary>Once a password or code has been looked at, what follows is saved even if the caller hangs up. Otherwise hanging up would keep
/// failures out of the log and old sessions alive. That is why these methods do not pass on the request's cancellation.</summary>
public static class AccountEndpoints
{
    public const string RateLimit = "account";
    private const string Issuer = "VitaLoom";

    public static void MapAccount(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Account");

        auth.MapGet("/session", GetSession).AllowAnonymous();
        auth.MapPost("/sign-in", SignIn).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/demo", Demo.StartAsync).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/code", EnterCode).RequiresStage(SessionStage.NeedsCode).RequireRateLimiting(RateLimit);
        auth.MapPost("/sign-out", SignOut)
            .RequiresStage(SessionStage.Active, SessionStage.NeedsCode, SessionStage.NeedsAuthenticatorSetup).AllowsDemo();
        auth.MapPost("/keep-alive", () => TypedResults.NoContent()).RequiresStage(SessionStage.Active).AllowsDemo();

        auth.MapPost("/confirm", ConfirmIdentity).RequiresStage(SessionStage.Active).RequireRateLimiting(RateLimit);

        auth.MapPost("/authenticator", BeginSetup)
            .RequiresStage(SessionStage.Active, SessionStage.NeedsAuthenticatorSetup).RequireRateLimiting(RateLimit);
        auth.MapPost("/authenticator/confirm", ConfirmSetup)
            .RequiresStage(SessionStage.Active, SessionStage.NeedsAuthenticatorSetup).RequireRateLimiting(RateLimit);

        auth.MapPost("/forgot-password", (ForgotPasswordRequest request, PasswordResetQueue queue) =>
        {
            queue.Request(request.Email);
            return TypedResults.Accepted((string?)null);
        }).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/reset-password", ResetPassword).AllowAnonymous().RequireRateLimiting(RateLimit);
        auth.MapPost("/change-password", ChangePassword).RequiresStage(SessionStage.Active).RequireRateLimiting(RateLimit);
        auth.MapPost("/change-email", ChangeEmail).RequiresStage(SessionStage.Active).RequireRateLimiting(RateLimit);
    }

    private static async Task<Ok<SessionResponse>> GetSession(CurrentUser current, ClinicDb db, IConfiguration config, CancellationToken ct)
    {
        var idle = (int)UserSession.IdleLimit.TotalSeconds;
        if (current is not { UserId: { } id, Role: { } role, Stage: { } stage })
            return TypedResults.Ok(new SessionResponse(null, null, null, [], idle, false, null, [], await db.Settings.Select(s => s.OrganisationName).SingleAsync(ct), 0, false, Demo.IsEnabled(config)));
        if (stage is not SessionStage.Active)
            return TypedResults.Ok(new SessionResponse(stage, null, null, [], idle, false, null, [], current.Settings.OrganisationName, 0, false, false));

        var user = await db.Users.Where(x => x.Id == id).Select(x => new { x.DisplayName, x.TwoFactorEnabled, x.Email }).SingleAsync(ct);
        var sites = await db.SitesFor(current).Where(s => s.IsActive).OrderBy(s => s.Name)
            .Select(s => new SiteName(s.Id, s.Name)).ToListAsync(ct);
        return TypedResults.Ok(new SessionResponse(
            stage, user.DisplayName, role, [.. PermissionMatrix.For(role).Where(p => p is not Permission.AiAssist || Assistant.IsEnabled(config)).Order()], idle, user.TwoFactorEnabled, user.Email, sites, current.Settings.OrganisationName, current.Settings.EmergencyHours, current.IsDemo, false));
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> SignIn(
        SignInRequest request, UserManager<User> users, Sessions sessions, Attempts attempts, ClinicDb db)
    {
        var user = await users.FindByEmailAsync(request.Email);
        var isAllowed = user is not null && await attempts.TakePasswordAsync(user.Id);
        var isCorrect = IsPassword(user, request.Password, users);
        if (user is null || !isAllowed || !isCorrect || !user.IsActive)
        {
            var hasJustLocked = isAllowed && !isCorrect && await attempts.IsPausedAsync(user!.Id);
            db.Audit(hasJustLocked ? AuditActions.LockedOut : AuditActions.SignInFailed, user is null ? null : nameof(User), user?.Id, userId: user?.Id, role: user?.Role);
            await db.SaveChangesAsync();
            return TypedResults.Problem("The email or password is incorrect, or the account is temporarily locked.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        await attempts.ClearPasswordAsync(user.Id);
        var stage = user.TwoFactorEnabled ? SessionStage.NeedsCode
            : PermissionMatrix.RequiresAuthenticator(user.Role) ? SessionStage.NeedsAuthenticatorSetup
            : SessionStage.Active;
        await StartSessionAsync(user, stage, sessions, attempts, db);
        return TypedResults.Ok(new StageResponse(stage));
    }

    /// <summary>Takes the same time when there is nothing to compare with, so timing does not reveal which emails have an account.</summary>
    private static bool IsPassword(User? user, string password, UserManager<User> users)
    {
        if (user?.PasswordHash is { } hash) return users.PasswordHasher.VerifyHashedPassword(user, hash, password) is not PasswordVerificationResult.Failed;
        users.PasswordHasher.HashPassword(null!, password);
        return false;
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> EnterCode(
        CodeRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, Attempts attempts, ClinicDb db)
    {
        // Counted before the user is loaded, so that saving the user cannot put the old count back.
        var isAllowed = await attempts.TakeCodeAsync(current.RequiredUserId);
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        var code = Digits(request);
        var isAccepted = isAllowed
            && (await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code)
                || (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded);
        // Nothing to revoke means that this sign-in was ended or used while the code was being checked.
        if (!isAccepted || await sessions.RevokeAsync(current.SessionId!.Value, CancellationToken.None) == 0)
        {
            db.Audit(AuditActions.AuthenticatorFailed, nameof(User), current.UserId);
            await db.SaveChangesAsync();
            if (await attempts.IsPausedAsync(current.RequiredUserId)) await sessions.RevokeUnfinishedAsync(current.RequiredUserId, CancellationToken.None);
            return WrongCode();
        }

        await attempts.ClearCodeAsync(user.Id);
        await StartSessionAsync(user, SessionStage.Active, sessions, attempts, db, hasConfirmed: true);
        return TypedResults.Ok(new StageResponse(SessionStage.Active));
    }

    /// <summary>Asks for a code again before something that changes who has access, so that a screen left open is not enough.</summary>
    private static async Task<Results<NoContent, ProblemHttpResult>> ConfirmIdentity(
        CodeRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db)
    {
        var isAllowed = await sessions.TakeCheckAsync(current.SessionId!.Value);
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        var isAccepted = isAllowed && user.TwoFactorEnabled
            && await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Digits(request));
        db.Audit(isAccepted ? AuditActions.IdentityConfirmed : AuditActions.AuthenticatorFailed, nameof(User), user.Id);
        await db.SaveChangesAsync();
        if (!isAccepted)
        {
            await sessions.RevokeIfTooManyChecksAsync(current.SessionId.Value);
            return WrongCode();
        }
        await sessions.PassedCheckAsync(current.SessionId.Value, user.SecurityStamp!, hasConfirmed: true);
        return TypedResults.NoContent();
    }

    private static string Digits(CodeRequest request) => request.Code.Replace(" ", "", StringComparison.Ordinal);

    private static ProblemHttpResult WrongCode() =>
        TypedResults.Problem("That code is not correct. Check the app and try again.", statusCode: StatusCodes.Status400BadRequest);

    /// <summary>Checks the password of the person who is signed in. Wrong ones are counted and logged, and too many end the session.</summary>
    /// <returns>The user, or null when the password is wrong.</returns>
    private static async Task<User?> WithPasswordAsync(string password, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db)
    {
        var isAllowed = await sessions.TakeCheckAsync(current.SessionId!.Value);
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        if (IsPassword(user, password, users) && isAllowed) return user;
        db.Audit(AuditActions.PasswordRefused, nameof(User), user.Id);
        await db.SaveChangesAsync();
        await sessions.RevokeIfTooManyChecksAsync(current.SessionId.Value);
        return null;
    }

    private static ProblemHttpResult WrongPassword() =>
        TypedResults.Problem("Your current password is not correct.", statusCode: StatusCodes.Status400BadRequest);

    private static async Task<NoContent> SignOut(CurrentUser current, Sessions sessions, ClinicDb db)
    {
        db.Audit(AuditActions.SignedOut);
        await sessions.RevokeAsync(current.SessionId!.Value, CancellationToken.None);
        await db.SaveChangesAsync();
        sessions.ClearCookie();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<AuthenticatorSetup>, ProblemHttpResult>> BeginSetup(
        AuthenticatorRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, ClinicDb db)
    {
        // Adding or replacing an authenticator from an open session would let a passer-by take over the account.
        var user = current.Stage is SessionStage.NeedsAuthenticatorSetup
            ? await users.FindByIdAsync(current.RequiredUserId.ToString())
            : await WithPasswordAsync(request.Password ?? "", current, users, sessions, db);
        if (user is null) return WrongPassword();
        if (user.TwoFactorEnabled)
            return TypedResults.Problem("An authenticator app is already set up. Ask an administrator to reset it.",
                statusCode: StatusCodes.Status409Conflict);

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!(await users.ResetAuthenticatorKeyAsync(user)).Succeeded) return ChangedMeanwhile();
        // A new key ends every other session. This one goes on.
        await sessions.PassedCheckAsync(current.SessionId!.Value, user.SecurityStamp!, hasConfirmed: false);
        await transaction.CommitAsync();
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        var uri = $"otpauth://totp/{Issuer}:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer={Issuer}&digits=6";
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return TypedResults.Ok(new AuthenticatorSetup(key, $"data:image/png;base64,{Convert.ToBase64String(png.GetGraphic(6))}"));
    }

    private static async Task<Results<Ok<RecoveryCodes>, ProblemHttpResult>> ConfirmSetup(
        CodeRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, Attempts attempts, ClinicDb db)
    {
        var user = (await users.FindByIdAsync(current.RequiredUserId.ToString()))!;
        if (user.TwoFactorEnabled
            || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Digits(request))) return WrongCode();

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded) return ChangedMeanwhile();
        if (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) is not { } codes) return ChangedMeanwhile();
        db.Audit(AuditActions.AuthenticatorEnabled, nameof(User), user.Id);
        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await StartSessionAsync(user, SessionStage.Active, sessions, attempts, db, hasConfirmed: true);
        await transaction.CommitAsync();
        return TypedResults.Ok(new RecoveryCodes([.. codes]));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ResetPassword(
        ResetPasswordRequest request, UserManager<User> users, PasswordResetQueue links, Sessions sessions, ClinicDb db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || !links.IsValid(user, request.Token)) return Expired();

        // The mailbox is proof enough to lift a lock that someone else caused. Saved together with the new password.
        (user.PasswordHash, user.LinkHash, user.LinkSentAt, user.HasChosenPassword, user.AccessFailedCount, user.LockoutEnd) = (null, null, null, true, 0, null);
        if (!(await users.AddPasswordAsync(user, request.NewPassword)).Succeeded) return Expired();
        await db.KnownDevices.Where(d => d.UserId == user.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.FailedCount, 0).SetProperty(d => d.LockedUntil, (DateTimeOffset?)null));
        db.Audit(AuditActions.PasswordChanged, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync();
        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await transaction.CommitAsync();
        return TypedResults.NoContent();

        static ProblemHttpResult Expired() => TypedResults.Problem("This link has expired, was already used, or was replaced by a newer one. Ask for a new one.",
            statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ChangePassword(
        ChangePasswordRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, Attempts attempts, ClinicDb db)
    {
        if (await WithPasswordAsync(request.CurrentPassword, current, users, sessions, db) is not { } user) return WrongPassword();
        await using var transaction = await db.Database.BeginTransactionAsync();
        user.LinkHash = null;
        if (!(await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword)).Succeeded) return ChangedMeanwhile();
        db.Audit(AuditActions.PasswordChanged, nameof(User), user.Id);
        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await StartSessionAsync(user, SessionStage.Active, sessions, attempts, db);
        await transaction.CommitAsync();
        return TypedResults.NoContent();
    }

    /// <summary>Only the owner can move an account to another mailbox, because whoever has the mailbox can set the password.</summary>
    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ChangeEmail(
        ChangeEmailRequest request, CurrentUser current, UserManager<User> users, Sessions sessions, Attempts attempts, PasswordResetQueue mail, ClinicDb db)
    {
        if (current.Role is Role.Patient)
            return TypedResults.Problem("Ask reception to change your email address.", statusCode: StatusCodes.Status409Conflict);
        if (await WithPasswordAsync(request.CurrentPassword, current, users, sessions, db) is not { } user) return WrongPassword();
        var (before, email) = (user.Email!, request.Email.Trim());
        if (await users.FindByEmailAsync(email) is { } other && other.Id != user.Id) return Input.Invalid("email", "Someone already has an account with this email.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        (user.UserName, user.Email, user.LinkHash) = (email, email, null);
        // This also saves the new address.
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return Input.Invalid("email", "This address cannot be used.");
        db.Audit(AuditActions.EmailChanged, nameof(User), user.Id);
        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await StartSessionAsync(user, SessionStage.Active, sessions, attempts, db);
        await transaction.CommitAsync();
        mail.Tell(before, "Your email address was changed",
            "The email address of your VitaLoom account was changed, so this one no longer works for it.\n\nIf you did not do this, tell an administrator now.");
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult ChangedMeanwhile() =>
        TypedResults.Problem("Your account was changed at the same moment. Nothing was saved. Try again.", statusCode: StatusCodes.Status409Conflict);

    private static async Task StartSessionAsync(User user, SessionStage stage, Sessions sessions, Attempts attempts, ClinicDb db, bool hasConfirmed = false)
    {
        sessions.Start(user, stage, hasConfirmed);
        if (stage is SessionStage.Active) db.Audit(AuditActions.SignedIn, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync();
        if (stage is SessionStage.Active) await attempts.RememberDeviceAsync(user.Id);
    }
}

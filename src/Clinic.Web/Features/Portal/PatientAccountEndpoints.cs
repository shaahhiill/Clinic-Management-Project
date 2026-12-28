using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Organisation;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Portal;

/// <param name="HasSignedIn">False until the patient has chosen a password.</param>
public sealed record PatientAccountResponse(string Email, bool HasSignedIn, IdentityCheck IdentityCheck, string InvitedBy, DateTimeOffset InvitedAt);

/// <param name="Account">Null when there is none.</param>
/// <param name="Email">Where an invitation would go.</param>
public sealed record PortalStatus(PatientAccountResponse? Account, string? Email);

public sealed record InvitePatientRequest(IdentityCheck IdentityCheck);

/// <summary>Reception opens and closes patients' logins. Nobody can open one for themselves.</summary>
public static class PatientAccountEndpoints
{
    public static void MapPatientAccounts(this IEndpointRouteBuilder app)
    {
        var account = app.MapGroup("/api/patients/{patientId:guid}/portal").WithTags("Portal");
        account.MapGet("", Get).Requires(Permission.PortalInvite);
        account.MapPost("", Invite).Requires(Permission.PortalInvite);
        account.MapPost("/send-link", SendLink).Requires(Permission.PortalInvite);
        account.MapPost("/end", End).Requires(Permission.PortalInvite);
    }

    private static async Task<Results<Ok<PortalStatus>, NotFound>> Get(Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Portal account", ct) is not { } patient) return TypedResults.NotFound();
        var account = await (from a in db.PatientAccounts
                             where a.PatientId == patientId && a.EndedAt == null
                             join u in db.Users on a.UserId equals u.Id
                             join staff in db.Users on a.InvitedBy equals staff.Id
                             select new PatientAccountResponse(u.Email!, u.PasswordHash != null, a.IdentityCheck, staff.DisplayName, a.InvitedAt)).SingleOrDefaultAsync(ct);
        return TypedResults.Ok(new PortalStatus(account, patient.Email));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Invite(
        Guid patientId, InvitePatientRequest request, ClinicDb db, Records records, CurrentUser current, UserManager<User> users, Sessions sessions, PasswordResetQueue links, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is not { } patient) return TypedResults.NotFound();
        if (patient.Email is not { } email) return Conflict("Add the patient's email address to their details first.");
        // Otherwise one person could enter an address of their own and then invite themselves to read this record.
        if (patient.EmailSetBy == current.UserId) return Conflict("You entered this email address. Ask a colleague to check it with the patient and send the invitation.");
        if (await db.PatientAccounts.AnyAsync(a => a.PatientId == patientId && a.EndedAt == null, ct)) return Conflict("This patient already has an account.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var name = $"{patient.FirstName} {patient.LastName}";
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new User { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = name, Role = Role.Patient };
            if (!(await users.CreateAsync(user)).Succeeded) return Conflict("This email address cannot be used for an account. Check it in the patient's details.");
        }
        // Someone coming back. Anyone else's address, even a relative's, would open this record to them.
        else if (user.Role is Role.Patient && !user.IsActive && await db.PatientAccounts.Where(a => a.UserId == user.Id).AllAsync(a => a.PatientId == patientId && a.EndedAt != null, ct))
        {
            // Nothing from before works any more: not the password, the authenticator, a link or a session.
            (user.IsActive, user.DisplayName, user.PasswordHash, user.TwoFactorEnabled) = (true, name, null, false);
            StaffEndpoints.EndCredentials(user);
            await sessions.RevokeAllAsync(user.Id, ct);
        }
        else return Conflict("This email address already belongs to another account. Each patient needs an address of their own.");

        db.Add(new PatientAccount { PatientId = patientId, UserId = user.Id, IdentityCheck = request.IdentityCheck, InvitedBy = current.RequiredUserId, InvitedAt = records.Now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        links.Invite(email);
        return TypedResults.NoContent();
    }

    /// <summary>To the address that was checked, whatever the record says now.</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> SendLink(Guid patientId, ClinicDb db, Records records, PasswordResetQueue links, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null || await OpenAccountAsync(patientId, db, ct) is not var (_, user)) return TypedResults.NotFound();
        if (links.IsTooSoon(user)) return PasswordResetQueue.TooSoon();
        links.Invite(user.Email!);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> End(
        Guid patientId, ClinicDb db, Records records, CurrentUser current, Sessions sessions, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null || await OpenAccountAsync(patientId, db, ct) is not var (account, user)) return TypedResults.NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        Close(account, user, current.RequiredUserId, records.Now);
        await db.SaveChangesAsync(ct);
        await sessions.RevokeAllAsync(user.Id, ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>All in one save, so that a sign-in at the same moment cannot undo a part of it.</summary>
    private static void Close(PatientAccount account, User user, Guid by, DateTimeOffset at)
    {
        (account.EndedAt, account.EndedBy, user.IsActive) = (at, by, false);
        StaffEndpoints.EndCredentials(user);
    }

    /// <summary>The account belongs to the address that was checked in person. When the record gets another address, the old one must not
    /// keep opening it. The caller saves.</summary>
    /// <returns>Whether there was an account to close.</returns>
    public static async Task<bool> CloseIfAddressChangedAsync(Patient patient, ClinicDb db, Guid by, DateTimeOffset at, CancellationToken ct)
    {
        if (await OpenAccountAsync(patient.Id, db, ct) is not var (account, user) || string.Equals(user.Email, patient.Email, StringComparison.OrdinalIgnoreCase)) return false;
        Close(account, user, by, at);
        return true;
    }

    private static async Task<(PatientAccount Account, User User)?> OpenAccountAsync(Guid patientId, ClinicDb db, CancellationToken ct) =>
        await (from a in db.PatientAccounts where a.PatientId == patientId && a.EndedAt == null join u in db.Users on a.UserId equals u.Id select new { a, u }).SingleOrDefaultAsync(ct) is { } found
            ? (found.a, found.u)
            : null;

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}

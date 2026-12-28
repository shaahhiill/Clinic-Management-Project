using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Organisation;

public sealed record StaffListItem(
    Guid Id, string Name, Role Role, string? JobTitle, string? Specialty, bool IsActive, IReadOnlyList<Guid> SiteIds);

/// <summary>Account details, for administrators only.</summary>
/// <param name="CanChangeEmail">False once the person has used the account. After that only they can change it.</param>
public sealed record StaffAccount(
    Guid Id, string Name, string Email, Role Role, string? JobTitle, string? Specialty, string? RegistrationNumber,
    bool IsActive, bool HasAuthenticator, bool HasSignedIn, bool CanChangeEmail, IReadOnlyList<Guid> SiteIds, string Version);

public sealed record StaffRequest(
    [property: Required(ErrorMessage = "Enter a name."), MaxLength(120)] string Name,
    [property: Required(ErrorMessage = "Enter an email."), EmailAddress(ErrorMessage = "Enter a full email address."), MaxLength(254)] string Email,
    Role Role,
    [property: MaxLength(100)] string? JobTitle,
    [property: MaxLength(100)] string? Specialty,
    [property: MaxLength(30)] string? RegistrationNumber,
    [property: MaxLength(100)] Guid[] SiteIds,
    bool IsActive, string? Version) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Role is Role.Patient) yield return new("Patients are invited from their record.", [nameof(Role)]);
        if (Role is not Role.Admin && SiteIds.Length == 0) yield return new("Choose at least one site.", [nameof(SiteIds)]);
    }
}

public static class StaffEndpoints
{
    public static void MapStaff(this IEndpointRouteBuilder app)
    {
        var staff = app.MapGroup("/api/staff").WithTags("Staff");
        staff.MapGet("", List).Requires(Permission.OrganisationRead);
        staff.MapGet("/{id:guid}", Get).Requires(Permission.UsersManage);
        staff.MapPost("", Add).Requires(Permission.UsersManage);
        staff.MapPut("/{id:guid}", Edit).Requires(Permission.UsersManage);
        staff.MapPost("/{id:guid}/invite", Invite).Requires(Permission.UsersManage);
        staff.MapPost("/{id:guid}/reset-authenticator", ResetAuthenticator).Requires(Permission.UsersManage);
    }

    private static IQueryable<User> Staff(ClinicDb db) => db.Users.Where(u => u.Role != Role.Patient);

    private static async Task<Ok<List<StaffListItem>>> List(ClinicDb db, CancellationToken ct) =>
        TypedResults.Ok(await Staff(db).OrderByDescending(u => u.IsActive).ThenBy(u => u.DisplayName)
            .Select(u => new StaffListItem(u.Id, u.DisplayName, u.Role, u.JobTitle, u.Specialty, u.IsActive,
                u.Sites.Select(s => s.SiteId).ToList()))
            .ToListAsync(ct));

    private static async Task<Results<Ok<StaffAccount>, NotFound>> Get(Guid id, ClinicDb db, CancellationToken ct) =>
        await Staff(db).Where(u => u.Id == id)
            .Select(u => new StaffAccount(u.Id, u.DisplayName, u.Email!, u.Role, u.JobTitle, u.Specialty, u.RegistrationNumber,
                u.IsActive, u.TwoFactorEnabled, u.PasswordHash != null, !u.HasChosenPassword, u.Sites.Select(s => s.SiteId).ToList(), u.ConcurrencyStamp!))
            .SingleOrDefaultAsync(ct) is { } account
            ? TypedResults.Ok(account)
            : TypedResults.NotFound();

    private static async Task<Results<Ok<Guid>, ValidationProblem, ProblemHttpResult>> Add(
        StaffRequest request, ClinicDb db, CurrentUser current, Records records, UserManager<User> users, PasswordResetQueue links, CancellationToken ct)
    {
        if (current.MustConfirm(records.Now) is { } confirm) return confirm;
        if (await UnknownSite(request, db, ct)) return Input.Invalid("siteIds", "Choose sites from the list.");
        var user = new User
        {
            Id = Guid.NewGuid(), UserName = request.Email.Trim(), Email = request.Email.Trim(),
            DisplayName = "", Role = request.Role, AccessSetBy = current.UserId,
        };
        Apply(request, user);
        var result = await users.CreateAsync(user);
        if (!result.Succeeded) return Input.Invalid("email", "Someone already has an account with this email, or it is not valid.");
        // No password is set here. The person chooses one through a link that only their mailbox receives.
        links.Invite(user.Email!);
        return TypedResults.Ok(user.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Edit(
        Guid id, StaffRequest request, ClinicDb db, CurrentUser current, Records records, UserManager<User> users, Sessions sessions, PasswordResetQueue links,
        CancellationToken ct)
    {
        if (await Staff(db).Include(u => u.Sites).SingleOrDefaultAsync(u => u.Id == id, ct) is not { } user)
            return TypedResults.NotFound();
        var email = request.Email.Trim();
        var (changesRole, changesActive, changesEmail) =
            (request.Role != user.Role, request.IsActive != user.IsActive, !string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase));
        // This also means the last administrator can never lock everyone out.
        if (id == current.UserId && (changesRole || changesActive))
            return Input.Invalid("role", "You cannot change your own role or deactivate yourself.");
        if (await UnknownSite(request, db, ct)) return Input.Invalid("siteIds", "Choose sites from the list.");
        // Whoever has the mailbox can set the password. So changing the address would hand over the account and everything it can open.
        if (changesEmail && user.HasChosenPassword)
            return Input.Invalid("email", "Only the owner can change this, in My account. If they have lost the mailbox, deactivate this account and add a new one.");
        if (changesEmail && await users.FindByEmailAsync(email) is not null)
            return Input.Invalid("email", "Someone already has an account with this email.");
        // Only its author can sign a note, and only in the role it was written in.
        if (changesRole && await db.Notes.AnyAsync(n => n.AuthorId == id && n.SignedAt == null, ct))
            return Input.Invalid("role", "This person has unsigned notes. They must sign them first.");
        var changesAccess = changesRole || changesActive || changesEmail;
        if (changesAccess && current.MustConfirm(records.Now) is { } confirm) return confirm;

        db.Entry(user).Property(x => x.ConcurrencyStamp).OriginalValue = request.Version;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        Apply(request, user);
        if (changesEmail)
        {
            user.UserName = user.Email = email;
            user.NormalizedUserName = user.NormalizedEmail = users.NormalizeEmail(email);
        }
        if (changesRole || changesEmail) user.AccessSetBy = current.UserId;
        // Closing an account ends the old password and authenticator for good. Opening it again starts with a new link.
        if (changesActive) (user.PasswordHash, user.TwoFactorEnabled) = (null, false);
        if (changesAccess) EndCredentials(user);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        if (changesAccess) await sessions.RevokeAllAsync(id, ct);
        await transaction.CommitAsync(ct);
        if (user.IsActive && user.PasswordHash is null && (changesActive || changesEmail)) links.Invite(user.Email!);
        return TypedResults.NoContent();
    }

    /// <summary>Ends every session and every link that was sent. The caller saves.</summary>
    public static void EndCredentials(User user) =>
        (user.SecurityStamp, user.ConcurrencyStamp, user.LinkHash, user.LinkSentAt) = (Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString(), null, null);

    private static async Task<Results<Accepted, NotFound, ProblemHttpResult>> Invite(
        Guid id, ClinicDb db, CurrentUser current, Records records, PasswordResetQueue links, CancellationToken ct)
    {
        if (await Staff(db).AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.PasswordHash == null, ct) is not { } user) return TypedResults.NotFound();
        if (current.MustConfirm(records.Now) is { } confirm) return confirm;
        if (links.IsTooSoon(user)) return PasswordResetQueue.TooSoon();
        links.Invite(user.Email!);
        return TypedResults.Accepted((string?)null);
    }

    /// <summary>For a lost phone. The person sets up a new one, and administrators must do so at their next sign-in.</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> ResetAuthenticator(
        Guid id, ClinicDb db, CurrentUser current, Records records, UserManager<User> users, Sessions sessions, CancellationToken ct)
    {
        if (await Staff(db).SingleOrDefaultAsync(u => u.Id == id, ct) is not { } user) return TypedResults.NotFound();
        if (id == current.UserId) return Conflict("Another administrator must reset yours.");
        if (current.MustConfirm(records.Now) is { } confirm) return confirm;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Each of these also changes the security stamp, which ends every session.
        if (!(await users.SetTwoFactorEnabledAsync(user, false)).Succeeded || !(await users.ResetAuthenticatorKeyAsync(user)).Succeeded)
            return Conflict("Someone else changed this account at the same moment. Nothing was saved. Try again.");
        db.Audit(AuditActions.AuthenticatorReset, nameof(User), id);
        await db.SaveChangesAsync(ct);
        await sessions.RevokeAllAsync(id, ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);

    private static async Task<bool> UnknownSite(StaffRequest request, ClinicDb db, CancellationToken ct) =>
        await db.Sites.CountAsync(s => request.SiteIds.Contains(s.Id), ct) != request.SiteIds.Distinct().Count();

    private static void Apply(StaffRequest request, User user)
    {
        user.DisplayName = request.Name.Trim();
        user.Role = request.Role;
        user.JobTitle = request.JobTitle.Clean();
        user.Specialty = request.Specialty.Clean();
        user.RegistrationNumber = request.RegistrationNumber.Clean();
        user.IsActive = request.IsActive;
        user.Sites.RemoveAll(s => !request.SiteIds.Contains(s.SiteId));
        foreach (var siteId in request.SiteIds.Distinct().Where(siteId => user.Sites.All(s => s.SiteId != siteId)))
            user.Sites.Add(new StaffSite { UserId = user.Id, SiteId = siteId });
    }
}

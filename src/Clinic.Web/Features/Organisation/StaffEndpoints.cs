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
public sealed record StaffAccount(
    Guid Id, string Name, string Email, Role Role, string? JobTitle, string? Specialty, string? RegistrationNumber,
    bool IsActive, bool HasAuthenticator, bool HasSignedIn, IReadOnlyList<Guid> SiteIds, string Version);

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
                u.IsActive, u.TwoFactorEnabled, u.PasswordHash != null, u.Sites.Select(s => s.SiteId).ToList(), u.ConcurrencyStamp!))
            .SingleOrDefaultAsync(ct) is { } account
            ? TypedResults.Ok(account)
            : TypedResults.NotFound();

    private static async Task<Results<Ok<Guid>, ValidationProblem>> Add(
        StaffRequest request, ClinicDb db, UserManager<User> users, PasswordResetQueue links, CancellationToken ct)
    {
        if (await UnknownSite(request, db, ct)) return Input.Invalid("siteIds", "Choose sites from the list.");
        var user = new User
        {
            Id = Guid.NewGuid(), UserName = request.Email.Trim(), Email = request.Email.Trim(),
            DisplayName = "", Role = request.Role,
        };
        Apply(request, user);
        var result = await users.CreateAsync(user);
        if (!result.Succeeded) return Input.Invalid("email", "Someone already has an account with this email, or it is not valid.");
        // No password is set here. The person chooses one through a link that only their mailbox receives.
        links.Invite(user.Email!);
        return TypedResults.Ok(user.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> Edit(
        Guid id, StaffRequest request, ClinicDb db, CurrentUser current, UserManager<User> users, Sessions sessions,
        CancellationToken ct)
    {
        if (await Staff(db).Include(u => u.Sites).SingleOrDefaultAsync(u => u.Id == id, ct) is not { } user)
            return TypedResults.NotFound();
        // This also means the last administrator can never lock everyone out.
        if (id == current.UserId && (request.Role != user.Role || !request.IsActive))
            return Input.Invalid("role", "You cannot change your own role or deactivate yourself.");
        if (await UnknownSite(request, db, ct)) return Input.Invalid("siteIds", "Choose sites from the list.");
        if (!string.Equals(request.Email.Trim(), user.Email, StringComparison.OrdinalIgnoreCase)
            && await users.FindByEmailAsync(request.Email.Trim()) is not null)
            return Input.Invalid("email", "Someone already has an account with this email.");

        db.Entry(user).Property(x => x.ConcurrencyStamp).OriginalValue = request.Version;
        var accessChanged = request.Role != user.Role || !request.IsActive;
        user.UserName = user.Email = request.Email.Trim();
        user.NormalizedUserName = user.NormalizedEmail = users.NormalizeEmail(user.Email);
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        Apply(request, user);
        await db.SaveChangesAsync(ct);
        if (accessChanged) await sessions.RevokeAllAsync(id, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Accepted, NotFound>> Invite(Guid id, ClinicDb db, PasswordResetQueue links, CancellationToken ct)
    {
        var email = await Staff(db).Where(u => u.Id == id && u.IsActive && u.PasswordHash == null).Select(u => u.Email).SingleOrDefaultAsync(ct);
        if (email is null) return TypedResults.NotFound();
        links.Invite(email);
        return TypedResults.Accepted((string?)null);
    }

    /// <summary>For a lost phone. The person sets up a new one, and administrators must do so at their next sign-in.</summary>
    private static async Task<Results<NoContent, NotFound>> ResetAuthenticator(
        Guid id, ClinicDb db, UserManager<User> users, Sessions sessions, CancellationToken ct)
    {
        if (await Staff(db).SingleOrDefaultAsync(u => u.Id == id, ct) is not { } user) return TypedResults.NotFound();
        db.Audit(AuditActions.AuthenticatorReset, nameof(User), id);
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await sessions.RevokeAllAsync(id, ct);
        return TypedResults.NoContent();
    }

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
